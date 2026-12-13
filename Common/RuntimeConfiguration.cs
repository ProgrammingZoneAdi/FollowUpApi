namespace FollowUpApi.Common;

public static class RuntimeConfiguration
{
    public static void Validate(IConfiguration config, bool development)
    {
        if (string.IsNullOrWhiteSpace(config.GetConnectionString("DefaultConnection")))
            throw new InvalidOperationException("ConnectionStrings:DefaultConnection must be configured server-side.");

        var zoneIds = config.GetSection("Institutes:TimeZones").GetChildren().Select(item => item.Value)
            .Append(config["Institutes:DefaultTimeZone"] ?? InstituteTime.DefaultZone);
        foreach (var id in zoneIds)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("Institute timezone must not be empty.");
            _ = TimeZoneInfo.FindSystemTimeZoneById(id);
        }

        var nativeOrigins = config.GetSection("Cors:AllowedNativeOrigins").Get<string[]>() ?? [];
        if (nativeOrigins.Any(origin => origin is not ("capacitor://localhost" or "https://localhost")))
            throw new InvalidOperationException("Cors:AllowedNativeOrigins supports only explicitly enabled Capacitor origins.");
        if (development) return;
        if (string.IsNullOrWhiteSpace(config["Reminders:KeyRingPath"]) || string.IsNullOrWhiteSpace(config["DataProtection:CertificateThumbprint"]))
            throw new InvalidOperationException("Production requires persistent Reminders:KeyRingPath and DataProtection:CertificateThumbprint for encrypted provider credentials and recovery across restarts.");
        var hosts = config["AllowedHosts"]?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        if (hosts.Length == 0 || hosts.Any(x => x.Contains('*') || x.Contains('/') || x.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Production requires explicit AllowedHosts DNS names, without wildcards or localhost.");
        var captureUrl = config["Capture:PublicFrontendUrl"];
        if (!string.IsNullOrWhiteSpace(captureUrl) &&
            (!Uri.TryCreate(captureUrl, UriKind.Absolute, out var captureUri)
             || captureUri.Scheme != "https" || captureUri.IsLoopback || captureUri.UserInfo.Length != 0
             || captureUri.Query.Length != 0 || captureUri.Fragment.Length != 0))
            throw new InvalidOperationException("Capture:PublicFrontendUrl must be a public HTTPS frontend URL in production, without credentials, query or fragment.");
        if (config.GetValue<bool>("Reminders:Push:Enabled") &&
            (string.IsNullOrWhiteSpace(config["Reminders:KeyRingPath"])
             || !Uri.TryCreate(config["Reminders:PublicApiBaseUrl"], UriKind.Absolute, out var pushApi)
             || pushApi.Scheme != "https" || pushApi.IsLoopback || pushApi.AbsolutePath != "/"
             || pushApi.Query.Length != 0 || pushApi.Fragment.Length != 0 || pushApi.UserInfo.Length != 0))
            throw new InvalidOperationException("Production push requires a persistent Reminders:KeyRingPath and a public HTTPS API origin without path, credentials or query.");
        var origins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (origins.Length == 0 || origins.Any(origin =>
            !Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || uri.Scheme != "https" || uri.IsLoopback || uri.Host.Contains('*')
            || uri.UserInfo.Length > 0 || origin != uri.GetLeftPart(UriPartial.Authority)))
            throw new InvalidOperationException("Production requires explicit HTTPS Cors:AllowedOrigins without localhost, wildcards, paths or trailing slashes.");
    }
}
