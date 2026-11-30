
namespace SorteFederation.Identity.Api;

public sealed class HumanVerification(IHttpClientFactory clients,IConfiguration config,TimeProvider clock)
{
    public string? SiteKey=>config["Identity:Recaptcha:SiteKey"];
    public bool Configured=>!string.IsNullOrWhiteSpace(SiteKey)&&!string.IsNullOrWhiteSpace(config["Identity:Recaptcha:SecretKey"])&&AllowedHosts().Length>0;
    private string[] AllowedHosts()=>config.GetSection("Identity:Recaptcha:AllowedHostnames").Get<string[]>()??[];
    public async Task VerifyAsync(string? token,CancellationToken ct)
    {
        if(!Configured)throw new IdentityFailure(503,"Human verification has not been configured. Contact your administrator.");
        if(token is not {Length:>0 and <=8192})throw new IdentityFailure(400,"Complete the human verification challenge.");
        Verification? result;
        try
        {
            using var body=new FormUrlEncodedContent(new Dictionary<string,string>{{"secret",config["Identity:Recaptcha:SecretKey"]!},{"response",token}});
            using var response=await clients.CreateClient("recaptcha").PostAsync("https://www.google.com/recaptcha/api/siteverify",body,ct);
            if(!response.IsSuccessStatusCode)throw new IdentityFailure(503,"Human verification is temporarily unavailable. Please try again.");
            result=await response.Content.ReadFromJsonAsync<Verification>(cancellationToken:ct);
        }
        catch(Exception ex) when(ex is HttpRequestException or System.Text.Json.JsonException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {throw new IdentityFailure(503,"Human verification is temporarily unavailable. Please try again.");}
        if(result is null || !result.Success || result.Errors is {Length:>0} || !string.IsNullOrEmpty(result.ErrorMessage) || result.Score is not null || result.Hostname is null || !AllowedHosts().Contains(result.Hostname,StringComparer.OrdinalIgnoreCase) || result.ChallengeAt is null || result.ChallengeAt<clock.GetUtcNow().AddMinutes(-2) || result.ChallengeAt>clock.GetUtcNow().AddSeconds(30))
            throw new IdentityFailure(400,"Human verification expired or failed. Please complete a new challenge.");
    }
    private sealed record Verification(bool Success,string? Hostname,[property:JsonPropertyName("challenge_ts")]DateTimeOffset? ChallengeAt,[property:JsonPropertyName("error-codes")]string[]? Errors,[property:JsonPropertyName("error")]string? ErrorMessage,double? Score);
}
