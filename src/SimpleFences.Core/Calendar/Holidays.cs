namespace SimpleFences.Core.Calendar;

/// <summary>Which calendar the user follows. Vietnamese national holidays are shown for everyone.</summary>
public enum Faith
{
    /// <summary>Solar and lunar dates, Vietnamese national and traditional holidays.</summary>
    General,

    /// <summary>Solar dates only, Catholic feasts (Lịch Công giáo).</summary>
    Catholic,

    /// <summary>Solar dates only, Protestant holidays (Tin Lành).</summary>
    Protestant,

    /// <summary>Solar and lunar dates, Buddhist days (Phật giáo).</summary>
    Buddhist,

    /// <summary>Solar and lunar dates, Cao Đài days.</summary>
    CaoDai,

    /// <summary>Solar and lunar dates, Hòa Hảo Buddhist days.</summary>
    HoaHao,
}

public enum HolidayKind
{
    /// <summary>Official day off in Vietnam.</summary>
    PublicHoliday,

    /// <summary>Traditional lunar festival (Tết Trung thu, Đoan ngọ…).</summary>
    Traditional,

    /// <summary>Commemorative day without a day off (8/3, 20/11…).</summary>
    Observance,

    /// <summary>Feast of the chosen faith.</summary>
    Religious,
}

/// <summary>A holiday on a given date. <see cref="IsMajor"/> days are coloured and announced.</summary>
public sealed record Holiday(string Key, string NameVi, string NameEn, HolidayKind Kind, bool IsMajor)
{
    public string Name(bool vietnamese) => vietnamese ? NameVi : NameEn;
}

/// <summary>Holidays for a date and a faith. Pure computation (lunar dates and Easter are calculated).</summary>
public static class Holidays
{
    /// <summary>Catholics and Protestants see solar dates only; everyone else also sees the lunar date.</summary>
    public static bool ShowsLunar(Faith faith) => faith is not (Faith.Catholic or Faith.Protestant);

    public static IReadOnlyList<Holiday> For(DateOnly date, Faith faith)
    {
        var list = new List<Holiday>();
        var lunar = LunarCalendar.FromSolar(date);
        AddNational(list, date, lunar);
        switch (faith)
        {
            case Faith.Catholic:
                AddCatholic(list, date);
                break;
            case Faith.Protestant:
                AddProtestant(list, date);
                break;
            case Faith.Buddhist:
                AddBuddhist(list, lunar);
                break;
            case Faith.CaoDai:
                AddCaoDai(list, lunar);
                break;
            case Faith.HoaHao:
                AddHoaHao(list, lunar);
                break;
        }

        return list;
    }

    /// <summary>Easter Sunday (Gregorian, anonymous algorithm).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    // ---- Vietnam (everyone) ------------------------------------------------------------------------------

    private static void AddNational(List<Holiday> list, DateOnly date, LunarDate lunar)
    {
        switch ((date.Month, date.Day))
        {
            case (1, 1): list.Add(new("newyear", "Tết Dương lịch", "New Year's Day", HolidayKind.PublicHoliday, true)); break;
            case (2, 3): list.Add(new("party", "Ngày thành lập Đảng CSVN", "Communist Party of Vietnam Day", HolidayKind.Observance, false)); break;
            case (2, 14): list.Add(new("valentine", "Lễ Tình nhân", "Valentine's Day", HolidayKind.Observance, false)); break;
            case (3, 8): list.Add(new("women", "Quốc tế Phụ nữ", "International Women's Day", HolidayKind.Observance, false)); break;
            case (3, 26): list.Add(new("youth", "Ngày thành lập Đoàn TNCS HCM", "Youth Union Day", HolidayKind.Observance, false)); break;
            case (4, 30): list.Add(new("reunification", "Ngày Giải phóng miền Nam, thống nhất đất nước", "Reunification Day", HolidayKind.PublicHoliday, true)); break;
            case (5, 1): list.Add(new("labour", "Quốc tế Lao động", "International Labour Day", HolidayKind.PublicHoliday, true)); break;
            case (5, 19): list.Add(new("hcm", "Ngày sinh Chủ tịch Hồ Chí Minh", "President Ho Chi Minh's Birthday", HolidayKind.Observance, false)); break;
            case (6, 1): list.Add(new("children", "Quốc tế Thiếu nhi", "Children's Day", HolidayKind.Observance, false)); break;
            case (6, 28): list.Add(new("family", "Ngày Gia đình Việt Nam", "Vietnamese Family Day", HolidayKind.Observance, false)); break;
            case (7, 27): list.Add(new("martyrs", "Ngày Thương binh Liệt sĩ", "War Invalids and Martyrs Day", HolidayKind.Observance, false)); break;
            case (8, 19): list.Add(new("revolution", "Cách mạng Tháng Tám", "August Revolution Day", HolidayKind.Observance, false)); break;
            case (9, 1): list.Add(new("national2", "Nghỉ lễ Quốc khánh", "National Day holiday", HolidayKind.PublicHoliday, true)); break;
            case (9, 2): list.Add(new("national", "Quốc khánh", "National Day", HolidayKind.PublicHoliday, true)); break;
            case (10, 20): list.Add(new("vnwomen", "Ngày Phụ nữ Việt Nam", "Vietnamese Women's Day", HolidayKind.Observance, false)); break;
            case (11, 20): list.Add(new("teachers", "Ngày Nhà giáo Việt Nam", "Vietnamese Teachers' Day", HolidayKind.Observance, false)); break;
            case (12, 22): list.Add(new("army", "Ngày thành lập QĐND Việt Nam", "People's Army Day", HolidayKind.Observance, false)); break;
            case (12, 24): list.Add(new("christmaseve", "Đêm Giáng sinh", "Christmas Eve", HolidayKind.Observance, false)); break;
        }

        if (!lunar.IsLeapMonth)
        {
            switch ((lunar.Month, lunar.Day))
            {
                case (1, 1): list.Add(new("tet1", "Tết Nguyên Đán (Mùng 1)", "Lunar New Year (day 1)", HolidayKind.PublicHoliday, true)); break;
                case (1, 2): list.Add(new("tet2", "Tết Nguyên Đán (Mùng 2)", "Lunar New Year (day 2)", HolidayKind.PublicHoliday, true)); break;
                case (1, 3): list.Add(new("tet3", "Tết Nguyên Đán (Mùng 3)", "Lunar New Year (day 3)", HolidayKind.PublicHoliday, true)); break;
                case (1, 15): list.Add(new("nguyentieu", "Tết Nguyên Tiêu (Rằm tháng Giêng)", "Lantern Festival", HolidayKind.Traditional, true)); break;
                case (3, 3): list.Add(new("hanthuc", "Tết Hàn thực", "Cold Food Festival", HolidayKind.Traditional, false)); break;
                case (3, 10): list.Add(new("hungkings", "Giỗ Tổ Hùng Vương", "Hung Kings' Commemoration", HolidayKind.PublicHoliday, true)); break;
                case (5, 5): list.Add(new("doanngo", "Tết Đoan ngọ", "Mid-year Festival (Doan Ngo)", HolidayKind.Traditional, false)); break;
                case (7, 15): list.Add(new("vulan", "Lễ Vu Lan (Rằm tháng Bảy)", "Vu Lan (Ghost Festival)", HolidayKind.Traditional, true)); break;
                case (8, 15): list.Add(new("trungthu", "Tết Trung thu", "Mid-Autumn Festival", HolidayKind.Traditional, true)); break;
                case (12, 23): list.Add(new("ongtao", "Ông Công Ông Táo", "Kitchen Gods' Day", HolidayKind.Traditional, false)); break;
            }
        }

        if (LunarCalendar.NewYearsEve(lunar.Year) == date)
        {
            list.Add(new("giaothua", "Giao thừa (30 Tết)", "Lunar New Year's Eve", HolidayKind.PublicHoliday, true));
        }
    }

    // ---- Christian (solar) ---------------------------------------------------------------------------------

    private static void AddCatholic(List<Holiday> list, DateOnly date)
    {
        AddMovableChristian(list, date, catholic: true);
        switch ((date.Month, date.Day))
        {
            case (1, 1): list.Add(new("mary_mother", "Lễ Đức Maria Mẹ Thiên Chúa", "Mary, Mother of God", HolidayKind.Religious, true)); break;
            case (2, 2): list.Add(new("presentation", "Lễ Dâng Chúa Giêsu vào Đền thánh", "Presentation of the Lord", HolidayKind.Religious, false)); break;
            case (3, 19): list.Add(new("joseph", "Lễ Thánh Giuse", "Saint Joseph", HolidayKind.Religious, true)); break;
            case (3, 25): list.Add(new("annunciation", "Lễ Truyền Tin", "Annunciation", HolidayKind.Religious, false)); break;
            case (6, 29): list.Add(new("peterpaul", "Lễ Thánh Phêrô và Phaolô", "Saints Peter and Paul", HolidayKind.Religious, false)); break;
            case (8, 15): list.Add(new("assumption", "Lễ Đức Mẹ Lên Trời", "Assumption of Mary", HolidayKind.Religious, true)); break;
            case (9, 8): list.Add(new("nativity_mary", "Lễ Sinh nhật Đức Maria", "Nativity of Mary", HolidayKind.Religious, false)); break;
            case (11, 1): list.Add(new("allsaints", "Lễ Các Thánh", "All Saints' Day", HolidayKind.Religious, true)); break;
            case (11, 2): list.Add(new("allsouls", "Lễ Cầu cho các tín hữu đã qua đời", "All Souls' Day", HolidayKind.Religious, false)); break;
            case (11, 24): list.Add(new("vnmartyrs", "Lễ Các Thánh Tử đạo Việt Nam", "Vietnamese Martyrs", HolidayKind.Religious, true)); break;
            case (12, 8): list.Add(new("immaculate", "Lễ Đức Mẹ Vô Nhiễm Nguyên Tội", "Immaculate Conception", HolidayKind.Religious, true)); break;
            case (12, 25): list.Add(new("christmas", "Lễ Giáng Sinh", "Christmas", HolidayKind.Religious, true)); break;
        }

        // Epiphany: in Vietnam celebrated on the Sunday between 2 and 8 January.
        if (date.Month == 1 && date.Day is >= 2 and <= 8 && date.DayOfWeek == DayOfWeek.Sunday)
        {
            list.Add(new("epiphany", "Lễ Chúa Hiển Linh", "Epiphany", HolidayKind.Religious, true));
        }

        var christmas = new DateOnly(date.Year, 12, 25);
        int toSunday = ((int)christmas.DayOfWeek + 7) % 7;
        var advent1 = christmas.AddDays(-(toSunday == 0 ? 7 : toSunday) - 21);
        if (date == advent1)
        {
            list.Add(new("advent", "Chúa nhật I Mùa Vọng", "First Sunday of Advent", HolidayKind.Religious, false));
        }
        else if (date == advent1.AddDays(-7))
        {
            list.Add(new("christking", "Lễ Chúa Giêsu Kitô Vua", "Christ the King", HolidayKind.Religious, true));
        }
    }

    private static void AddProtestant(List<Holiday> list, DateOnly date)
    {
        AddMovableChristian(list, date, catholic: false);
        switch ((date.Month, date.Day))
        {
            case (10, 31): list.Add(new("reformation", "Lễ Kỷ niệm Cải chánh", "Reformation Day", HolidayKind.Religious, false)); break;
            case (12, 25): list.Add(new("christmas", "Lễ Giáng Sinh", "Christmas", HolidayKind.Religious, true)); break;
        }
    }

    private static void AddMovableChristian(List<Holiday> list, DateOnly date, bool catholic)
    {
        var easter = Easter(date.Year);
        int offset = date.DayNumber - easter.DayNumber;
        Holiday? holiday = offset switch
        {
            -46 => new("ashwednesday", "Thứ Tư Lễ Tro", "Ash Wednesday", HolidayKind.Religious, catholic),
            -7 => new("palmsunday", "Chúa nhật Lễ Lá", "Palm Sunday", HolidayKind.Religious, true),
            -3 => new("holythursday", "Thứ Năm Tuần Thánh", "Maundy Thursday", HolidayKind.Religious, catholic),
            -2 => new("goodfriday", "Thứ Sáu Tuần Thánh", "Good Friday", HolidayKind.Religious, true),
            -1 => catholic ? new("eastervigil", "Đêm Vọng Phục Sinh", "Easter Vigil", HolidayKind.Religious, false) : null,
            0 => new("easter", "Lễ Phục Sinh", "Easter Sunday", HolidayKind.Religious, true),
            7 => catholic ? new("mercy", "Chúa nhật Lòng Thương Xót", "Divine Mercy Sunday", HolidayKind.Religious, false) : null,
            39 => new("ascension", "Lễ Chúa Thăng Thiên", "Ascension", HolidayKind.Religious, true),
            49 => new("pentecost", "Lễ Chúa Thánh Thần Hiện Xuống", "Pentecost", HolidayKind.Religious, true),
            56 => catholic ? new("trinity", "Lễ Chúa Ba Ngôi", "Trinity Sunday", HolidayKind.Religious, false) : null,
            63 => catholic ? new("corpuschristi", "Lễ Mình Máu Thánh Chúa", "Corpus Christi", HolidayKind.Religious, false) : null,
            68 => catholic ? new("sacredheart", "Lễ Thánh Tâm Chúa Giêsu", "Sacred Heart", HolidayKind.Religious, false) : null,
            _ => null,
        };
        if (holiday is not null)
        {
            list.Add(holiday);
        }
    }

    // ---- Lunar faiths -----------------------------------------------------------------------------------------

    private static void AddBuddhist(List<Holiday> list, LunarDate lunar)
    {
        if (lunar.IsLeapMonth)
        {
            return;
        }

        Holiday? holiday = (lunar.Month, lunar.Day) switch
        {
            (1, 1) => new("dilac", "Vía Đức Phật Di Lặc", "Maitreya Buddha Day", HolidayKind.Religious, false),
            (2, 8) => new("xuatgia", "Đức Phật Thích Ca xuất gia", "Renunciation of the Buddha", HolidayKind.Religious, false),
            (2, 15) => new("nietban", "Đức Phật Thích Ca nhập Niết bàn", "Parinirvana Day", HolidayKind.Religious, true),
            (2, 19) => new("quanam1", "Vía Quán Thế Âm Bồ Tát đản sanh", "Avalokiteśvara's Birthday", HolidayKind.Religious, true),
            (4, 15) => new("phatdan", "Lễ Phật Đản", "Vesak (Buddha's Birthday)", HolidayKind.Religious, true),
            (6, 19) => new("quanam2", "Vía Quán Thế Âm Bồ Tát thành đạo", "Avalokiteśvara's Enlightenment", HolidayKind.Religious, false),
            (7, 15) => new("vulan_b", "Lễ Vu Lan báo hiếu", "Ullambana (Vu Lan)", HolidayKind.Religious, true),
            (7, 30) => new("diatang", "Vía Đức Địa Tạng Bồ Tát", "Kṣitigarbha Day", HolidayKind.Religious, false),
            (9, 19) => new("quanam3", "Vía Quán Thế Âm Bồ Tát xuất gia", "Avalokiteśvara's Renunciation", HolidayKind.Religious, false),
            (11, 17) => new("adida", "Vía Đức Phật A Di Đà", "Amitābha Buddha Day", HolidayKind.Religious, true),
            (12, 8) => new("thanhdao", "Đức Phật Thích Ca thành đạo", "Bodhi Day", HolidayKind.Religious, true),
            (_, 1) => new("mung1", "Mùng Một (sám hối)", "First day of the lunar month", HolidayKind.Religious, false),
            (_, 15) => new("ram", "Ngày Rằm (sám hối)", "Full moon day", HolidayKind.Religious, false),
            _ => null,
        };
        if (holiday is not null)
        {
            list.Add(holiday);
        }
    }

    private static void AddCaoDai(List<Holiday> list, LunarDate lunar)
    {
        if (lunar.IsLeapMonth)
        {
            return;
        }

        Holiday? holiday = (lunar.Month, lunar.Day) switch
        {
            (1, 9) => new("chiton", "Đại lễ Vía Đức Chí Tôn", "Supreme Being's Day", HolidayKind.Religious, true),
            (1, 15) => new("thuongnguon", "Lễ Thượng Ngươn", "Thuong Nguon Festival", HolidayKind.Religious, true),
            (7, 15) => new("trungnguon", "Lễ Trung Ngươn", "Trung Nguon Festival", HolidayKind.Religious, true),
            (8, 15) => new("dieutri", "Hội Yến Diêu Trì Cung", "Dieu Tri Palace Festival", HolidayKind.Religious, true),
            (10, 15) => new("khaidao_cd", "Lễ Hạ Ngươn – Khai Đạo", "Ha Nguon & Founding Day", HolidayKind.Religious, true),
            (_, 1) => new("socd", "Lễ Sóc (Mùng Một)", "First day of the lunar month", HolidayKind.Religious, false),
            (_, 15) => new("vongcd", "Lễ Vọng (Rằm)", "Full moon day", HolidayKind.Religious, false),
            _ => null,
        };
        if (holiday is not null)
        {
            list.Add(holiday);
        }
    }

    private static void AddHoaHao(List<Holiday> list, LunarDate lunar)
    {
        if (lunar.IsLeapMonth)
        {
            return;
        }

        Holiday? holiday = (lunar.Month, lunar.Day) switch
        {
            (2, 25) => new("thonan", "Lễ Tưởng niệm Đức Huỳnh Giáo chủ", "Founder's Memorial", HolidayKind.Religious, true),
            (4, 8) => new("phatdan_hh", "Lễ Phật Đản", "Buddha's Birthday", HolidayKind.Religious, true),
            (5, 18) => new("khaidao_hh", "Đại lễ Khai đạo Phật giáo Hòa Hảo", "Hoa Hao Founding Day", HolidayKind.Religious, true),
            (11, 25) => new("dansanh", "Lễ Đản sanh Đức Huỳnh Giáo chủ", "Founder's Birthday", HolidayKind.Religious, true),
            (_, 1) => new("mung1_hh", "Mùng Một", "First day of the lunar month", HolidayKind.Religious, false),
            (_, 15) => new("ram_hh", "Ngày Rằm", "Full moon day", HolidayKind.Religious, false),
            _ => null,
        };
        if (holiday is not null)
        {
            list.Add(holiday);
        }
    }
}
