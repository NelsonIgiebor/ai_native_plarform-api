using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace SorteFederation.ApiDefaults;

public static class ApiDocumentation
{
    public static bool DocumentationEnabled(this WebApplication app)=>app.Environment.IsDevelopment()||app.Configuration.GetValue("ApiDocumentation:Enabled",false);
    public static void UseApiDocumentationAccess(this WebApplication app)
    {
        app.Use(async(http,next)=>
        {
            var path=http.Request.Path.Value??"";
            if(!path.StartsWith("/api/v1/docs",StringComparison.OrdinalIgnoreCase)&&!path.EndsWith("/openapi.json",StringComparison.OrdinalIgnoreCase)) {await next(http);return;}
            http.Response.Headers.CacheControl="no-store";
            if(!app.DocumentationEnabled()){http.Response.StatusCode=404;return;}
            // Only the physical loopback connection without forwarded headers is
            // trusted for anonymous development access. A remote client cannot turn
            // itself into a local caller by supplying Host or X-Forwarded-For.
            if(app.Environment.IsDevelopment()&&http.Connection.RemoteIpAddress is {} ip&&IPAddress.IsLoopback(ip)&&
                !http.Request.Headers.ContainsKey("X-Forwarded-For")&&!http.Request.Headers.ContainsKey("Forwarded")) {await next(http);return;}
            if(!http.Request.IsHttps||http.Request.Headers.TryGetValue("X-Forwarded-Proto",out var proto)&&proto!="https")
            {http.Response.StatusCode=403;return;}
            var username=app.Configuration["ApiDocumentation:Username"];var password=app.Configuration["ApiDocumentation:Password"];
            if(string.IsNullOrEmpty(username)||password is null||password.Length<24){http.Response.StatusCode=503;return;}
            var limiter=http.RequestServices.GetRequiredService<BasicAttemptLimiter>();
            using var lease=await limiter.AcquireAsync(http);
            if(!lease.IsAcquired){http.Response.StatusCode=429;return;}
            var header=http.Request.Headers.Authorization.ToString();var valid=false;
            if(header.Length<2048&&header.StartsWith("Basic ",StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var decoded=Encoding.UTF8.GetString(Convert.FromBase64String(header[6..]));
                    valid=CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(decoded)),SHA256.HashData(Encoding.UTF8.GetBytes(username+":"+password)));
                }
                catch(FormatException){}
            }
            if(!valid){http.Response.Headers.WWWAuthenticate="Basic realm=\"Sorte API documentation\", charset=\"UTF-8\"";http.Response.StatusCode=401;return;}
            http.Request.Headers.Remove("Authorization");
            await next(http);
        });
    }
}
