using System.Net.Http.Headers;
using System.Text.Json;

namespace BitBrush.App.Services;

/// <summary>A published release that is newer than the running build.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string Name, string Url, string Notes, DateTimeOffset? PublishedAt);

public enum UpdateCheckStatus
{
    UpdateAvailable,
    UpToDate,
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, UpdateInfo? Update = null, string? Error = null);

/// <summary>
/// Checks the project's GitHub releases for a newer version. Only the public "latest release" endpoint is queried
/// (drafts and pre-releases are excluded by GitHub); nothing about the user or their files is sent.
/// </summary>
public sealed class UpdateService
{
    public const string Owner = "ClaudiuJitea";
    public const string Repository = "BitBrushLX";
    public const string ReleasesPage = $"https://github.com/{Owner}/{Repository}/releases";
    private const string LatestReleaseApi = $"https://api.github.com/repos/{Owner}/{Repository}/releases/latest";

    /// <summary>How long an automatic check waits before checking again.</summary>
    public static readonly TimeSpan AutomaticInterval = TimeSpan.FromHours(24);

    private readonly HttpMessageHandler? _handler;

    public UpdateService(HttpMessageHandler? handler = null) => _handler = handler;

    /// <summary>The running build's version (from the assembly, i.e. Directory.Build.props).</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
    }

    public async Task<UpdateCheckResult> CheckAsync(Version current, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = _handler is null ? new HttpClient() : new HttpClient(_handler, disposeHandler: false);
            client.Timeout = TimeSpan.FromSeconds(15);
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("BitBrushLX", current.ToString(3)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate); // No published release yet.
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: $"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.");

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var release = ParseRelease(json);
            if (release is null)
                return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: "The release information could not be read.");
            return release.Version > current
                ? new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, release)
                : new UpdateCheckResult(UpdateCheckStatus.UpToDate);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: "The update server did not respond in time.");
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, Error: $"Could not reach the update server ({ex.Message}).");
        }
    }

    /// <summary>Parses a GitHub release JSON object; null when it is a draft/pre-release or has no usable version tag.</summary>
    public static UpdateInfo? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (GetBool(root, "draft") || GetBool(root, "prerelease")) return null;

            string tag = GetString(root, "tag_name") ?? "";
            if (!TryParseVersion(tag, out var version)) return null;

            string name = GetString(root, "name") is { Length: > 0 } n ? n : tag;
            string notes = GetString(root, "body") ?? "";
            DateTimeOffset? published = root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String
                && p.TryGetDateTimeOffset(out var when) ? when : null;
            return new UpdateInfo(version, tag, name, SafeReleaseUrl(GetString(root, "html_url")), notes.Trim(), published);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Accepts tags like "v1.2.3", "1.2", "v1.2.3-beta+build"; the suffix is ignored.</summary>
    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        int cut = s.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s.Contains('.') ? s : s + ".0", out var parsed)) return false;
        version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        return true;
    }

    /// <summary>Whether an automatic (startup) check is due.</summary>
    public static bool IsAutomaticCheckDue(AppSettings settings, DateTime utcNow)
        => settings.CheckForUpdates
           && (settings.LastUpdateCheckUtc is not { } last || utcNow - last >= AutomaticInterval || last > utcNow);

    /// <summary>Running inside a Flatpak sandbox, where updates come from the Flatpak remote, not the release page.</summary>
    public static bool IsFlatpak => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FLATPAK_ID"));

    // Only ever hand a link to this project's own GitHub pages to xdg-open.
    private static string SafeReleaseUrl(string? url)
        => url is not null && url.StartsWith($"https://github.com/{Owner}/{Repository}/", StringComparison.Ordinal) ? url : ReleasesPage;

    private static string? GetString(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool GetBool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
