namespace SimpleFences.Core.Calendar;

/// <summary>A day of the Vietnamese lunisolar calendar.</summary>
public readonly record struct LunarDate(int Day, int Month, int Year, bool IsLeapMonth)
{
    public override string ToString() => $"{Day}/{Month}{(IsLeapMonth ? "N" : string.Empty)}/{Year}";
}

/// <summary>
/// Vietnamese lunar calendar (Âm lịch), computed for the UTC+7 time zone with the astronomical algorithm published by
/// Hồ Ngọc Đức (new moons and solar terms from Jean Meeus' formulas). Valid roughly 1800–2199. Pure arithmetic: no
/// tables, no I/O. Differs from the Chinese calendar in some years (for example Tết 1985 and 2007), as it should.
/// </summary>
public static class LunarCalendar
{
    private const double TimeZone = 7.0;

    private static readonly string[] Stems = ["Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ", "Canh", "Tân", "Nhâm", "Quý"];
    private static readonly string[] Branches = ["Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi"];

    public static LunarDate FromSolar(DateOnly date)
    {
        int dayNumber = JulianDay(date.Day, date.Month, date.Year);
        int k = (int)Math.Floor((dayNumber - 2415021.076998695) / 29.530588853);
        int monthStart = NewMoonDay(k + 1);
        if (monthStart > dayNumber)
        {
            monthStart = NewMoonDay(k);
        }

        int a11 = LunarMonth11(date.Year);
        int b11 = a11;
        int lunarYear;
        if (a11 >= monthStart)
        {
            lunarYear = date.Year;
            a11 = LunarMonth11(date.Year - 1);
        }
        else
        {
            lunarYear = date.Year + 1;
            b11 = LunarMonth11(date.Year + 1);
        }

        int lunarDay = dayNumber - monthStart + 1;
        int diff = (int)Math.Floor((monthStart - a11) / 29.0);
        bool leap = false;
        int lunarMonth = diff + 11;
        if (b11 - a11 > 365)
        {
            int leapMonthDiff = LeapMonthOffset(a11);
            if (diff >= leapMonthDiff)
            {
                lunarMonth = diff + 10;
                if (diff == leapMonthDiff)
                {
                    leap = true;
                }
            }
        }

        if (lunarMonth > 12)
        {
            lunarMonth -= 12;
        }

        if (lunarMonth >= 11 && diff < 4)
        {
            lunarYear -= 1;
        }

        return new LunarDate(lunarDay, lunarMonth, lunarYear, leap);
    }

    /// <summary>The solar date of a lunar day; null when that day does not exist (e.g. a leap month that year has none).</summary>
    public static DateOnly? ToSolar(int lunarDay, int lunarMonth, int lunarYear, bool leapMonth = false)
    {
        if (lunarDay is < 1 or > 30 || lunarMonth is < 1 or > 12)
        {
            return null;
        }

        int a11, b11;
        if (lunarMonth < 11)
        {
            a11 = LunarMonth11(lunarYear - 1);
            b11 = LunarMonth11(lunarYear);
        }
        else
        {
            a11 = LunarMonth11(lunarYear);
            b11 = LunarMonth11(lunarYear + 1);
        }

        int k = (int)Math.Floor(0.5 + (a11 - 2415021.076998695) / 29.530588853);
        int off = lunarMonth - 11;
        if (off < 0)
        {
            off += 12;
        }

        if (b11 - a11 > 365)
        {
            int leapOff = LeapMonthOffset(a11);
            int leapMonthNumber = leapOff - 2;
            if (leapMonthNumber < 0)
            {
                leapMonthNumber += 12;
            }

            if (leapMonth && lunarMonth != leapMonthNumber)
            {
                return null;
            }

            if (leapMonth || off >= leapOff)
            {
                off += 1;
            }
        }
        else if (leapMonth)
        {
            return null;
        }

        int monthStart = NewMoonDay(k + off);
        int nextStart = NewMoonDay(k + off + 1);
        if (lunarDay > nextStart - monthStart)
        {
            return null; // day 30 of a 29-day month
        }

        return FromJulianDay(monthStart + lunarDay - 1);
    }

    /// <summary>Number of days of the lunar month that contains <paramref name="date"/> (29 or 30).</summary>
    public static int MonthLength(DateOnly date)
    {
        var lunar = FromSolar(date);
        var first = date.AddDays(1 - lunar.Day);
        return FromSolar(first.AddDays(29)).Day == 30 ? 30 : 29;
    }

    /// <summary>Last day of lunar month 12 (the eve of Tết, "Giao thừa") of the given lunar year.</summary>
    public static DateOnly? NewYearsEve(int lunarYear) => ToSolar(1, 1, lunarYear + 1)?.AddDays(-1);

    public static string YearName(int lunarYear) => Stems[Mod(lunarYear + 6, 10)] + " " + Branches[Mod(lunarYear + 8, 12)];

    public static string MonthName(LunarDate lunar) =>
        Stems[Mod(lunar.Year * 12 + lunar.Month + 3, 10)] + " " + Branches[Mod(lunar.Month + 1, 12)];

    public static string DayName(DateOnly date)
    {
        int jd = JulianDay(date.Day, date.Month, date.Year);
        return Stems[Mod(jd + 9, 10)] + " " + Branches[Mod(jd + 1, 12)];
    }

    // ---- Astronomy (Meeus, as adapted by Hồ Ngọc Đức) ---------------------------------------------------

    internal static int JulianDay(int dd, int mm, int yy)
    {
        int a = (14 - mm) / 12;
        int y = yy + 4800 - a;
        int m = mm + 12 * a - 3;
        int jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - y / 100 + y / 400 - 32045;
        if (jd < 2299161)
        {
            jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - 32083;
        }

        return jd;
    }

    internal static DateOnly FromJulianDay(int jd)
    {
        int a, b, c;
        if (jd > 2299160)
        {
            a = jd + 32044;
            b = (4 * a + 3) / 146097;
            c = a - b * 146097 / 4;
        }
        else
        {
            b = 0;
            c = jd + 32082;
        }

        int d = (4 * c + 3) / 1461;
        int e = c - 1461 * d / 4;
        int m = (5 * e + 2) / 153;
        int day = e - (153 * m + 2) / 5 + 1;
        int month = m + 3 - 12 * (m / 10);
        int year = b * 100 + d - 4800 + m / 10;
        return new DateOnly(year, month, day);
    }

    private static int NewMoonDay(int k) => (int)Math.Floor(NewMoon(k) + 0.5 + TimeZone / 24);

    private static double NewMoon(int k)
    {
        double t = k / 1236.85;
        double t2 = t * t;
        double t3 = t2 * t;
        double dr = Math.PI / 180;
        double jd1 = 2415020.75933 + 29.53058868 * k + 0.0001178 * t2 - 0.000000155 * t3;
        jd1 += 0.00033 * Math.Sin((166.56 + 132.87 * t - 0.009173 * t2) * dr);
        double m = 359.2242 + 29.10535608 * k - 0.0000333 * t2 - 0.00000347 * t3;
        double mpr = 306.0253 + 385.81691806 * k + 0.0107306 * t2 + 0.00001236 * t3;
        double f = 21.2964 + 390.67050646 * k - 0.0016528 * t2 - 0.00000239 * t3;
        double c1 = (0.1734 - 0.000393 * t) * Math.Sin(m * dr) + 0.0021 * Math.Sin(2 * dr * m);
        c1 = c1 - 0.4068 * Math.Sin(mpr * dr) + 0.0161 * Math.Sin(dr * 2 * mpr);
        c1 -= 0.0004 * Math.Sin(dr * 3 * mpr);
        c1 = c1 + 0.0104 * Math.Sin(dr * 2 * f) - 0.0051 * Math.Sin(dr * (m + mpr));
        c1 = c1 - 0.0074 * Math.Sin(dr * (m - mpr)) + 0.0004 * Math.Sin(dr * (2 * f + m));
        c1 = c1 - 0.0004 * Math.Sin(dr * (2 * f - m)) - 0.0006 * Math.Sin(dr * (2 * f + mpr));
        c1 = c1 + 0.0010 * Math.Sin(dr * (2 * f - mpr)) + 0.0005 * Math.Sin(dr * (2 * mpr + m));
        double deltat = t < -11
            ? 0.001 + 0.000839 * t + 0.0002261 * t2 - 0.00000845 * t3 - 0.000000081 * t * t3
            : -0.000278 + 0.000265 * t + 0.000262 * t2;
        return jd1 + c1 - deltat;
    }

    /// <summary>Sun longitude at local midnight of a Julian day, as one of 12 sectors (0..11).</summary>
    private static int SunSector(int dayNumber)
    {
        double t = (dayNumber - 0.5 - TimeZone / 24 - 2451545.0) / 36525;
        double t2 = t * t;
        double dr = Math.PI / 180;
        double m = 357.52910 + 35999.05030 * t - 0.0001559 * t2 - 0.00000048 * t * t2;
        double l0 = 280.46645 + 36000.76983 * t + 0.0003032 * t2;
        double dl = (1.914600 - 0.004817 * t - 0.000014 * t2) * Math.Sin(dr * m);
        dl = dl + (0.019993 - 0.000101 * t) * Math.Sin(dr * 2 * m) + 0.000290 * Math.Sin(dr * 3 * m);
        double l = (l0 + dl) * dr;
        l -= Math.PI * 2 * Math.Floor(l / (Math.PI * 2));
        return (int)Math.Floor(l / Math.PI * 6);
    }

    /// <summary>Day number of the start of lunar month 11 (the month containing the winter solstice) of a solar year.</summary>
    private static int LunarMonth11(int year)
    {
        int off = JulianDay(31, 12, year) - 2415021;
        int k = (int)Math.Floor(off / 29.530588853);
        int nm = NewMoonDay(k);
        if (SunSector(nm) >= 9)
        {
            nm = NewMoonDay(k - 1);
        }

        return nm;
    }

    private static int LeapMonthOffset(int a11)
    {
        int k = (int)Math.Floor((a11 - 2415021.076998695) / 29.530588853 + 0.5);
        int last;
        int i = 1;
        int arc = SunSector(NewMoonDay(k + i));
        do
        {
            last = arc;
            i++;
            arc = SunSector(NewMoonDay(k + i));
        }
        while (arc != last && i < 14);

        return i - 1;
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;
}
