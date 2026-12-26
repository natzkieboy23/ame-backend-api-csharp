using System.Net.Http;
namespace AmeSync.Api;

public sealed record ApiState(bool Ok, string Text);

/// <summary>Asks whether the API that the scanner phones use is running and can read its database.</summary>
public static class ApiCheck
{
    public const string DefaultUrl = "http://localhost:5141";

    /// <summary>The address without a closing slash, or null when it is not an http address.</summary>
    public static string? Clean(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0
            ? uri.GetLeftPart(UriPartial.Path).TrimEnd('/') : null;

    /// <summary>Never throws. Reads the API's own description, which old versions have too.</summary>
    public static async Task<ApiState> RunAsync(HttpClient http, string url)
    {
        try
        {
            using var answer = await http.GetAsync($"{url}/swagger/v1/swagger.json");
            var text = await answer.Content.ReadAsStringAsync();
            if (!answer.IsSuccessStatusCode || !text.Contains("Inventory Management API", StringComparison.Ordinal))
                return new(false, $"Something else answers at {url}");
            if (!await ReadsDataAsync(http, url)) return new(false, $"Running at {url}, but it cannot read its database: phones get errors");
            return text.Contains("/api/transferinventory", StringComparison.OrdinalIgnoreCase)
                ? new(true, $"Running at {url}")
                : new(false, $"Old version at {url}: phones cannot send transfers");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            return new(false, $"Not running at {url}: phones cannot connect");
        }
    }

    /// <summary>The API starts even when MySQL refuses its login, so ask for a short list. No answer in time counts as failed.</summary>
    private static async Task<bool> ReadsDataAsync(HttpClient http, string url)
    {
        try
        {
            using var answer = await http.GetAsync($"{url}/api/inventorysite");
            return answer.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return false; }
    }
}
