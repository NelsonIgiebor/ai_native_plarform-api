using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace UppaFederation.Integrations.Logo.Endpoints;

public readonly record struct Query<T>(T Value) where T : class, new()
{
    private static readonly PropertyInfo[] Props = typeof(T)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0)
        .ToArray();

    public static ValueTask<Query<T>> BindAsync(HttpContext context)
    {
        var obj = new T();
        foreach (var p in Props)
        {
            if (!context.Request.Query.TryGetValue(p.Name, out var raw)) continue;   // keys are case-insensitive
            var text = raw.ToString();
            if (string.IsNullOrEmpty(text)) continue;

            var target = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
            try
            {
                p.SetValue(obj, Convert.ChangeType(text, target, CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
            {
                throw new BadHttpRequestException($"Invalid value '{text}' for query parameter '{p.Name}'.");
            }
        }
        return ValueTask.FromResult(new Query<T>(obj));
    }
}
