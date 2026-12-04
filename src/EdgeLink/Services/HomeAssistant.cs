using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EdgeLink.Services;

/// <summary>An input_number helper in Home Assistant, which an automation applies to a tablet.</summary>
internal sealed record HomeAssistantNumber(string EntityId, string Name, double Value, double Min, double Max, double Step) {
    public int Percent => Core.BrightnessScale.ToPercent(Value, Min, Max);
}

/// <summary>The few REST API calls EdgeLink needs: list the input_number helpers, read one, set one.</summary>
internal sealed class HomeAssistant(string url, string token) {
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private readonly string _base = NormalizeUrl(url);

    /// <summary>Accepts what people type: a bare host, a trailing slash, the address of a dashboard page.</summary>
    public static string NormalizeUrl(string url)
    {
        url = url.Trim();
        if (url.Length == 0) return "";
        if (!url.Contains("://")) url = "http://" + url;

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : url.TrimEnd('/');
    }

    /// <summary>Checks the address and the token, returning the Home Assistant version.</summary>
    public async Task<string> CheckAsync()
    {
        using var config = await GetJsonAsync("/api/config");
        return config.RootElement.TryGetProperty("version", out var version) ? version.GetString() ?? "" : "";
    }

    public async Task<List<HomeAssistantNumber>> ListNumbersAsync()
    {
        using var states = await GetJsonAsync("/api/states");
        return states.RootElement.EnumerateArray()
            .Select(Parse)
            .OfType<HomeAssistantNumber>()
            .OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<HomeAssistantNumber> GetNumberAsync(string entityId)
    {
        using var state = await GetJsonAsync("/api/states/" + Uri.EscapeDataString(entityId));
        return Parse(state.RootElement) ?? throw new HomeAssistantException($"{entityId} is not a number helper.");
    }

    public async Task SetNumberAsync(HomeAssistantNumber number, int percent)
    {
        var value = Core.BrightnessScale.FromPercent(percent, number.Min, number.Max, number.Step);
        var body = $"{{\"entity_id\":{JsonSerializer.Serialize(number.EntityId)},\"value\":{value.ToString(CultureInfo.InvariantCulture)}}}";

        using var request = Request(HttpMethod.Post, "/api/services/input_number/set_value");
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await SendAsync(request);
    }

    private static HomeAssistantNumber? Parse(JsonElement state)
    {
        if (!state.TryGetProperty("entity_id", out var id) || id.GetString() is not { } entityId || !entityId.StartsWith("input_number.")) return null;

        var attributes = state.TryGetProperty("attributes", out var a) ? a : default;

        double Attribute(string name, double fallback) =>
            attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

        var name = attributes.ValueKind == JsonValueKind.Object && attributes.TryGetProperty("friendly_name", out var n) ? n.GetString() ?? entityId : entityId;
        var value = state.TryGetProperty("state", out var s) && double.TryParse(s.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

        return new HomeAssistantNumber(entityId, name, value, Attribute("min", 0), Attribute("max", 100), Attribute("step", 1));
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        if (_base.Length == 0) throw new HomeAssistantException("The Home Assistant address is not set.");

        var request = new HttpRequestMessage(method, _base + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private async Task<JsonDocument> GetJsonAsync(string path)
    {
        using var request = Request(HttpMethod.Get, path);
        using var response = await SendAsync(request);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        HttpResponseMessage response;
        try {
            response = await Http.SendAsync(request);
        }
        catch (TaskCanceledException) {
            throw new HomeAssistantException("Home Assistant did not answer in time.");
        }
        catch (HttpRequestException e) {
            throw new HomeAssistantException($"Cannot reach Home Assistant ({e.HttpRequestError switch {
                HttpRequestError.NameResolutionError => "unknown host name",
                HttpRequestError.ConnectionError => "connection refused",
                HttpRequestError.SecureConnectionError => "secure connection failed",
                _ => e.Message
            }}).");
        }

        if (response.IsSuccessStatusCode) return response;

        var status = response.StatusCode;
        response.Dispose();
        throw new HomeAssistantException(status switch {
            System.Net.HttpStatusCode.Unauthorized => "Home Assistant rejected the token.",
            System.Net.HttpStatusCode.NotFound => "Home Assistant does not know this entity.",
            _ => $"Home Assistant answered {(int) status} {status}."
        });
    }
}

internal sealed class HomeAssistantException(string message) : Exception(message);

/// <summary>Keeps the access token unreadable to anyone but the current Windows user (DPAPI).</summary>
internal static class Secret {
    public static string Protect(string plain) =>
        plain.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string stored)
    {
        if (stored.Length == 0) return "";

        try {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException) {
            // copied from another user or another computer
            return "";
        }
    }
}
