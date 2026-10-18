using System.Globalization;
using System.Text;
using SimpleFences.Core.Widgets;

namespace SimpleFences.Core.Weather;

/// <summary>
/// Built-in list of places (Vietnam first, then large cities elsewhere), searched on the PC: choosing a place
/// never contacts a geocoding service. Any other place can be entered as coordinates.
/// </summary>
public static class WeatherPlaces
{
    private sealed record Entry(string Name, string Country, double Lat, double Lon, string[] Aliases);

    private static readonly Entry[] Entries =
    [
        new("Hà Nội", "VN", 21.03, 105.85, ["Hanoi"]),
        new("TP. Hồ Chí Minh", "VN", 10.78, 106.70, ["Ho Chi Minh", "HCM", "Sài Gòn", "Saigon"]),
        new("Đà Nẵng", "VN", 16.05, 108.21, ["Da Nang"]),
        new("Hải Phòng", "VN", 20.86, 106.68, []),
        new("Cần Thơ", "VN", 10.03, 105.78, []),
        new("Huế", "VN", 16.46, 107.59, ["Hue"]),
        new("Nha Trang", "VN", 12.24, 109.19, []),
        new("Đà Lạt", "VN", 11.94, 108.44, ["Dalat"]),
        new("Vũng Tàu", "VN", 10.35, 107.08, []),
        new("Quy Nhơn", "VN", 13.78, 109.22, []),
        new("Buôn Ma Thuột", "VN", 12.67, 108.04, ["Ban Me Thuot"]),
        new("Vinh", "VN", 18.68, 105.68, []),
        new("Hạ Long", "VN", 20.95, 107.08, ["Ha Long"]),
        new("Thái Nguyên", "VN", 21.59, 105.85, []),
        new("Nam Định", "VN", 20.42, 106.17, []),
        new("Thanh Hóa", "VN", 19.81, 105.78, []),
        new("Biên Hòa", "VN", 10.95, 106.82, ["Dong Nai"]),
        new("Thủ Dầu Một", "VN", 10.98, 106.65, ["Binh Duong"]),
        new("Long Xuyên", "VN", 10.39, 105.44, ["An Giang"]),
        new("Rạch Giá", "VN", 10.01, 105.08, ["Kien Giang"]),
        new("Cà Mau", "VN", 9.18, 105.15, []),
        new("Phan Thiết", "VN", 10.93, 108.10, ["Mui Ne"]),
        new("Pleiku", "VN", 13.98, 108.00, ["Gia Lai"]),
        new("Kon Tum", "VN", 14.35, 108.00, []),
        new("Lào Cai", "VN", 22.48, 103.97, []),
        new("Sa Pa", "VN", 22.34, 103.84, ["Sapa"]),
        new("Điện Biên Phủ", "VN", 21.39, 103.02, ["Dien Bien"]),
        new("Sơn La", "VN", 21.33, 103.91, []),
        new("Hà Giang", "VN", 22.82, 104.98, []),
        new("Cao Bằng", "VN", 22.67, 106.26, []),
        new("Lạng Sơn", "VN", 21.85, 106.76, []),
        new("Lai Châu", "VN", 22.40, 103.46, []),
        new("Bắc Kạn", "VN", 22.15, 105.83, []),
        new("Tuyên Quang", "VN", 21.82, 105.21, []),
        new("Yên Bái", "VN", 21.72, 104.91, []),
        new("Việt Trì", "VN", 21.32, 105.40, ["Phu Tho"]),
        new("Vĩnh Yên", "VN", 21.31, 105.60, ["Vinh Phuc"]),
        new("Bắc Giang", "VN", 21.27, 106.19, []),
        new("Bắc Ninh", "VN", 21.19, 106.08, []),
        new("Hải Dương", "VN", 20.94, 106.33, []),
        new("Hưng Yên", "VN", 20.65, 106.05, []),
        new("Hòa Bình", "VN", 20.81, 105.34, []),
        new("Phủ Lý", "VN", 20.54, 105.91, ["Ha Nam"]),
        new("Thái Bình", "VN", 20.45, 106.34, []),
        new("Ninh Bình", "VN", 20.25, 105.97, []),
        new("Móng Cái", "VN", 21.52, 107.97, []),
        new("Đồng Hới", "VN", 17.47, 106.62, ["Quang Binh"]),
        new("Đông Hà", "VN", 16.82, 107.10, ["Quang Tri"]),
        new("Hội An", "VN", 15.88, 108.33, []),
        new("Tam Kỳ", "VN", 15.57, 108.47, ["Quang Nam"]),
        new("Quảng Ngãi", "VN", 15.12, 108.80, []),
        new("Tuy Hòa", "VN", 13.10, 109.30, ["Phu Yen"]),
        new("Phan Rang - Tháp Chàm", "VN", 11.57, 108.99, ["Ninh Thuan"]),
        new("Bảo Lộc", "VN", 11.55, 107.81, []),
        new("Gia Nghĩa", "VN", 12.00, 107.69, ["Dak Nong"]),
        new("Đồng Xoài", "VN", 11.53, 106.88, ["Binh Phuoc"]),
        new("Tây Ninh", "VN", 11.31, 106.10, []),
        new("Tân An", "VN", 10.54, 106.41, ["Long An"]),
        new("Mỹ Tho", "VN", 10.36, 106.36, ["Tien Giang"]),
        new("Bến Tre", "VN", 10.24, 106.38, []),
        new("Vĩnh Long", "VN", 10.25, 105.97, []),
        new("Trà Vinh", "VN", 9.93, 106.35, []),
        new("Cao Lãnh", "VN", 10.46, 105.63, ["Dong Thap"]),
        new("Sóc Trăng", "VN", 9.60, 105.97, []),
        new("Bạc Liêu", "VN", 9.29, 105.72, []),
        new("Vị Thanh", "VN", 9.78, 105.47, ["Hau Giang"]),
        new("Châu Đốc", "VN", 10.70, 105.12, []),
        new("Phú Quốc", "VN", 10.22, 103.96, []),
        new("Côn Đảo", "VN", 8.68, 106.61, []),
        new("Tokyo", "JP", 35.68, 139.69, []),
        new("Osaka", "JP", 34.69, 135.50, []),
        new("Seoul", "KR", 37.57, 126.98, []),
        new("Busan", "KR", 35.18, 129.08, []),
        new("Bắc Kinh", "CN", 39.90, 116.40, ["Beijing"]),
        new("Thượng Hải", "CN", 31.23, 121.47, ["Shanghai"]),
        new("Hồng Kông", "HK", 22.32, 114.17, ["Hong Kong"]),
        new("Đài Bắc", "TW", 25.03, 121.57, ["Taipei"]),
        new("Singapore", "SG", 1.35, 103.82, []),
        new("Bangkok", "TH", 13.76, 100.50, []),
        new("Kuala Lumpur", "MY", 3.14, 101.69, []),
        new("Jakarta", "ID", -6.21, 106.85, []),
        new("Manila", "PH", 14.60, 120.98, []),
        new("Phnom Penh", "KH", 11.56, 104.92, ["Phnom Pênh"]),
        new("Viêng Chăn", "LA", 17.97, 102.63, ["Vientiane"]),
        new("Yangon", "MM", 16.84, 96.17, []),
        new("New Delhi", "IN", 28.61, 77.21, []),
        new("Mumbai", "IN", 19.08, 72.88, []),
        new("Dubai", "AE", 25.20, 55.27, []),
        new("Istanbul", "TR", 41.01, 28.98, []),
        new("Sydney", "AU", -33.87, 151.21, []),
        new("Melbourne", "AU", -37.81, 144.96, []),
        new("Auckland", "NZ", -36.85, 174.76, []),
        new("London", "GB", 51.51, -0.13, ["Luân Đôn"]),
        new("Paris", "FR", 48.86, 2.35, []),
        new("Berlin", "DE", 52.52, 13.40, []),
        new("Frankfurt", "DE", 50.11, 8.68, []),
        new("Amsterdam", "NL", 52.37, 4.90, []),
        new("Praha", "CZ", 50.08, 14.44, ["Prague"]),
        new("Warszawa", "PL", 52.23, 21.01, ["Warsaw", "Vác-sa-va"]),
        new("Moskva", "RU", 55.76, 37.62, ["Moscow", "Mát-xcơ-va"]),
        new("Rome", "IT", 41.90, 12.50, ["Roma"]),
        new("Madrid", "ES", 40.42, -3.70, []),
        new("Oslo", "NO", 59.91, 10.75, []),
        new("Stockholm", "SE", 59.33, 18.07, []),
        new("Helsinki", "FI", 60.17, 24.94, []),
        new("New York", "US", 40.71, -74.01, []),
        new("Washington, D.C.", "US", 38.91, -77.04, []),
        new("Los Angeles", "US", 34.05, -118.24, []),
        new("San Francisco", "US", 37.77, -122.42, []),
        new("Seattle", "US", 47.61, -122.33, []),
        new("Houston", "US", 29.76, -95.37, []),
        new("Chicago", "US", 41.88, -87.63, []),
        new("Toronto", "CA", 43.65, -79.38, []),
        new("Vancouver", "CA", 49.28, -123.12, []),
        new("Mexico City", "MX", 19.43, -99.13, []),
        new("São Paulo", "BR", -23.55, -46.63, []),
        new("Cairo", "EG", 30.04, 31.24, []),
        new("Johannesburg", "ZA", -26.20, 28.05, []),
    ];

    public static int Count => Entries.Length;

    /// <summary>The default suggestion for a new weather widget.</summary>
    public static WeatherPlace Default => ToPlace(Entries[0]);

    /// <summary>Places whose name or alias contains every word typed (accents, case and "đ" ignored).</summary>
    public static IReadOnlyList<WeatherPlace> Search(string? query, int max = 12)
    {
        var words = Normalize(query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return Entries.Take(max).Select(ToPlace).ToList();
        }

        return Entries
            .Select((entry, index) => (entry, index, keys: new[] { entry.Name }.Concat(entry.Aliases).Select(Normalize).ToList()))
            .Where(x => x.keys.Any(k => words.All(w => k.Contains(w, StringComparison.Ordinal))))
            .OrderBy(x => x.keys.Any(k => k.StartsWith(words[0], StringComparison.Ordinal)) ? 0 : 1)
            .ThenBy(x => x.index)
            .Take(max)
            .Select(x => ToPlace(x.entry))
            .ToList();
    }

    /// <summary>"Hà Nội" and "ha noi" compare equal; also used for any text search in the app.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static WeatherPlace ToPlace(Entry entry) => new(entry.Country == "VN" ? entry.Name : $"{entry.Name}, {entry.Country}", entry.Lat, entry.Lon);
}
