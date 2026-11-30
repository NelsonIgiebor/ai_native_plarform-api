using System.Diagnostics;
using System.Text.Json;
using Hangfire;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.PostgreSql;
using Hangfire.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection; 
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using SorteFederation.Messaging;
using SorteFederation.Notifications;
using SorteFederation.Rules;
using SorteFederation.Execution.Contracts;

namespace SorteFederation.Workflows;

public static class WorkflowQueue
{
    public static IServiceCollection AddWorkflowQueue(this IServiceCollection services, IConfiguration configuration, bool runWorker = false)
    {
        services.AddDbContextFactory<ExecutionDbContext>((sp,options)=>options.UseNpgsql(configuration.GetConnectionString("workflowdb")
            ?? throw new InvalidOperationException("Workflow database connection required.")));
        services.AddSingleton<ScheduleStore>();
        services.AddSingleton<ProcessEngine>();
        services.AddTransient<ProcessWorkflowJob>();
        services.AddHttpClient("process-integrations",c=>c.Timeout=TimeSpan.FromSeconds(5)).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
        services.AddPlatformOutbox<ExecutionDbContext>("workflowdb");
        services.AddSingleton<EmailDeliveryStore>();
        services.TryAddTransient<IEmailSender,SmtpEmailSender>();
        services.AddTransient<EmailWorkflowJob>();
        services.AddSingleton<RuleEvaluator>();
        services.AddTransient<RuleWorkflowJob>();
        services.AddHangfire(options =>
        {
            var connection = configuration.GetConnectionString("workflowdb") ?? throw new InvalidOperationException("Workflow database connection is required.");
            options.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(storage => storage.UseNpgsqlConnection(connection), new PostgreSqlStorageOptions
            {
                SchemaName = "hangfire", PrepareSchemaIfNecessary = false,
                QueuePollInterval = TimeSpan.FromSeconds(1), DistributedLockTimeout = TimeSpan.FromSeconds(3)
            }).UseFilter(new TenantJobFilter());
        });
        if (runWorker)
        {
            services.AddHostedService<ScheduleReconciler>();
            services.AddHostedService<ProcessDispatcher>();
            var concurrency = configuration.GetValue("Workflows:WorkerCount", 4);
            if (concurrency is < 1 or > 32) throw new InvalidOperationException("Workflow worker count must be 1–32.");
            services.AddHangfireServer(options => { options.Queues = ["workflows"]; options.WorkerCount = concurrency; });
        }
        return services;
    }
}

public sealed class TenantJobFilter : JobFilterAttribute, IClientFilter
{
    public void OnCreating(CreatingContext context)
    {
        if(context.Job.Args.Count<1 || context.Job.Args[0] is not string json)
            throw new InvalidOperationException("Only registered versioned workflow activities can be queued.");
        Guid tenant,user; int version;
        if(context.Job.Type==typeof(RuleWorkflowJob) && context.Job.Method.Name==nameof(RuleWorkflowJob.EvaluateV1))
        { var job=JsonSerializer.Deserialize<RuleJobV1>(json)??throw new InvalidOperationException("Invalid rule envelope."); tenant=job.TenantId; user=job.UserId; version=job.SchemaVersion; }
        else if(context.Job.Type==typeof(EmailWorkflowJob) && context.Job.Method.Name==nameof(EmailWorkflowJob.SendV1))
        { var job=JsonSerializer.Deserialize<EmailJobV1>(json)??throw new InvalidOperationException("Invalid email envelope."); tenant=job.TenantId; user=job.UserId; version=job.SchemaVersion; }
        else if(context.Job.Type==typeof(ProcessWorkflowJob) && context.Job.Method.Name==nameof(ProcessWorkflowJob.StartV1))
        {var job=JsonSerializer.Deserialize<ProcessJobV1>(json)??throw new InvalidOperationException("Invalid process envelope.");tenant=job.TenantId;user=job.UserId;version=job.SchemaVersion;}
        else throw new InvalidOperationException("Only registered versioned workflow activities can be queued.");
        if (version != 1 || tenant == Guid.Empty || user == Guid.Empty)
            throw new InvalidOperationException("Workflow requires a valid tenant and caller context.");
        context.SetJobParameter("TenantId", tenant);
        context.SetJobParameter("UserId", user);
    }
    public void OnCreated(CreatedContext context) { }
}

public sealed class RuleWorkflowJob(RuleEvaluator rules, JobStorage storage)
{
    public static readonly ActivitySource ActivitySource = new("Sorte.Workflows");
    [Queue("workflows")]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 5, 15, 30 })]
    public Task EvaluateV1(string envelopeJson, PerformContext context, CancellationToken ct)
    {
        var job = JsonSerializer.Deserialize<RuleJobV1>(envelopeJson) ?? throw new InvalidOperationException("Invalid workflow envelope.");
        if (job.SchemaVersion != 1 || job.TenantId == Guid.Empty || job.UserId == Guid.Empty) throw new InvalidOperationException("Missing workflow tenant context.");
        ActivityContext.TryParse(job.TraceParent, null, out var parent);
        using var activity = ActivitySource.StartActivity("rule.evaluate", ActivityKind.Consumer, parent);
        activity?.SetTag("tenant.id", job.TenantId.ToString());
        activity?.SetTag("correlation.id", job.CorrelationId);
        using var connection = job.ScheduleId.HasValue ? storage.GetConnection() : null;
        IDisposable? overlapLock = null;
        try
        {
            if(job.ScheduleId is { } scheduleId)
                overlapLock = connection!.AcquireDistributedLock($"schedule-run:{job.TenantId:N}:{scheduleId:N}",TimeSpan.Zero);
        }
        catch(Hangfire.Storage.DistributedLockTimeoutException)
        {
            context.SetJobParameter("ResultV1",JsonSerializer.Serialize(new RuleResultV1(true,JsonSerializer.SerializeToElement(new { skipped=true,reason="overlap" }),null)));
            return Task.CompletedTask;
        }
        using var heldLock = overlapLock;
        var result = rules.Evaluate(job.Request, job.UserId, job.TenantId, ct);
        // Hangfire uses Newtonsoft; explicitly encode JsonElement-containing wire DTOs.
        context.SetJobParameter("ResultV1", JsonSerializer.Serialize(result));
        return Task.CompletedTask;
    }
}
