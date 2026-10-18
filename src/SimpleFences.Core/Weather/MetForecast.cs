using System.Globalization;
using System.Text.Json;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Core.Weather;

public enum WeatherCondition
{
    Unknown,
    Clear,
    PartlyCloudy,
    Cloudy,
    Fog,
    Rain,
    Sleet,
    Snow,
    Thunder,
}

/// <summary>What the weather widget shows. Temperatures are in °C.</summary>
public sealed record WeatherNow(
    double Temperature, WeatherCondition Condition, bool IsNight, double? High, double? Low, DateTimeOffset ForecastTime, DateTimeOffset? UpdatedAt);

/// <summary>
/// MET Norway Locationforecast 2.0 "compact" (https://api.met.no/weatherapi/locationforecast/2.0/documentation).
/// Free, no API key, data licensed CC BY 4.0 / NLOD 2.0 (commercial use allowed with credit to MET Norway).
/// </summary>
public static class MetForecast
{
    public const string Endpoint = "https://api.met.no/weatherapi/locationforecast/2.0/compact";

    /// <summary>Credit required by the licence (shown in the widget).</summary>
    public const string Attribution = "MET Norway";

    /// <summary>
    /// Request for a place. Coordinates are rounded to 2 decimals (about 1 km): enough for a forecast, less
    /// precise than the user's real location, and within MET's "max 4 decimals" rule.
    /// </summary>
    public static Uri RequestUri(WeatherPlace place) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{Endpoint}?lat={Math.Round(place.Latitude, 2):0.##}&lon={Math.Round(place.Longitude, 2):0.##}"));

    public static WeatherCondition ConditionFromSymbol(string? symbol)
    {
        if (string.IsNullOrEmpty(symbol))
        {
            return WeatherCondition.Unknown;
        }

        string s = symbol.ToLowerInvariant();
        if (s.Contains("thunder", StringComparison.Ordinal))
        {
            return WeatherCondition.Thunder;
        }

        if (s.Contains("sleet", StringComparison.Ordinal))
        {
            return WeatherCondition.Sleet;
        }

        if (s.Contains("snow", StringComparison.Ordinal))
        {
            return WeatherCondition.Snow;
        }

        if (s.Contains("rain", StringComparison.Ordinal))
        {
            return WeatherCondition.Rain;
        }

        if (s.StartsWith("fog", StringComparison.Ordinal))
        {
            return WeatherCondition.Fog;
        }

        if (s.StartsWith("partlycloudy", StringComparison.Ordinal) || s.StartsWith("fair", StringComparison.Ordinal))
        {
            return WeatherCondition.PartlyCloudy;
        }

        if (s.StartsWith("cloudy", StringComparison.Ordinal))
        {
            return WeatherCondition.Cloudy;
        }

        return s.StartsWith("clearsky", StringComparison.Ordinal) ? WeatherCondition.Clear : WeatherCondition.Unknown;
    }

    public static bool IsNightSymbol(string? symbol) => symbol?.EndsWith("_night", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Current conditions at <paramref name="now"/> plus the range for the next 24 hours.</summary>
    /// <exception cref="FormatException">The response is not a usable forecast.</exception>
    public static WeatherNow Parse(string json, DateTimeOffset now)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var properties = document.RootElement.GetProperty("properties");
            DateTimeOffset? updated = properties.TryGetProperty("meta", out var meta) && meta.TryGetProperty("updated_at", out var u) && u.TryGetDateTimeOffset(out var at) ? at : null;

            var entries = new List<(DateTimeOffset Time, JsonElement Data)>();
            foreach (var step in properties.GetProperty("timeseries").EnumerateArray())
            {
                if (step.TryGetProperty("time", out var time) && time.TryGetDateTimeOffset(out var t) && step.TryGetProperty("data", out var data))
                {
                    entries.Add((t, data));
                }
            }

            if (entries.Count == 0)
            {
                throw new FormatException("The forecast has no time steps.");
            }

            entries.Sort((a, b) => a.Time.CompareTo(b.Time));
            var current = entries.LastOrDefault(e => e.Time <= now);
            if (current.Data.ValueKind == JsonValueKind.Undefined)
            {
                current = entries[0];
            }

            double temperature = Temperature(current.Data) ?? throw new FormatException("No temperature.");
            string? symbol = Symbol(current.Data);
            var range = entries.Where(e => e.Time >= now.AddHours(-1) && e.Time <= now.AddHours(24))
                .Select(e => Temperature(e.Data)).OfType<double>().ToList();
            return new WeatherNow(
                temperature, ConditionFromSymbol(symbol), IsNightSymbol(symbol),
                range.Count > 0 ? range.Max() : null, range.Count > 0 ? range.Min() : null, current.Time, updated);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FormatException("The forecast could not be read.", ex);
        }
    }

    public static double Convert(double celsius, TemperatureUnit unit) =>
        unit == TemperatureUnit.Fahrenheit ? celsius * 9 / 5 + 32 : celsius;

    private static double? Temperature(JsonElement data) =>
        data.TryGetProperty("instant", out var instant) && instant.TryGetProperty("details", out var details)
        && details.TryGetProperty("air_temperature", out var t) && t.TryGetDouble(out double value) ? value : null;

    private static string? Symbol(JsonElement data)
    {
        foreach (string period in (string[])["next_1_hours", "next_6_hours", "next_12_hours"])
        {
            if (data.TryGetProperty(period, out var p) && p.TryGetProperty("summary", out var summary)
                && summary.TryGetProperty("symbol_code", out var code) && code.GetString() is { Length: > 0 } s)
            {
                return s;
            }
        }

        return null;
    }
}
