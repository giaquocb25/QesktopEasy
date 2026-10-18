using System.Globalization;

namespace SimpleFences.Core.Items;

/// <summary>
/// "Natural" order like Explorer: digit runs compare by numeric value ("File 2" before "File 10"),
/// text compares case-insensitively with the current culture (Vietnamese diacritics sort correctly).
/// </summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    private readonly CompareInfo _compareInfo;

    public NaturalStringComparer(CultureInfo? culture = null)
    {
        _compareInfo = (culture ?? CultureInfo.CurrentCulture).CompareInfo;
    }

    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            bool xDigit = char.IsAsciiDigit(x[i]);
            bool yDigit = char.IsAsciiDigit(y[j]);

            if (xDigit && yDigit)
            {
                int xStart = i, yStart = j;
                while (i < x.Length && char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                var xRun = x.AsSpan(xStart, i - xStart).TrimStart('0');
                var yRun = y.AsSpan(yStart, j - yStart).TrimStart('0');
                if (xRun.Length != yRun.Length)
                {
                    return xRun.Length.CompareTo(yRun.Length);
                }

                int digits = xRun.SequenceCompareTo(yRun);
                if (digits != 0)
                {
                    return Math.Sign(digits);
                }

                // Same value: fewer leading zeros first.
                int zeros = (i - xStart).CompareTo(j - yStart);
                if (zeros != 0)
                {
                    return zeros;
                }
            }
            else if (xDigit != yDigit)
            {
                // Digits sort before text, as in Explorer.
                return xDigit ? -1 : 1;
            }
            else
            {
                int xStart = i, yStart = j;
                while (i < x.Length && !char.IsAsciiDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && !char.IsAsciiDigit(y[j]))
                {
                    j++;
                }

                int text = _compareInfo.Compare(x.AsSpan(xStart, i - xStart), y.AsSpan(yStart, j - yStart), CompareOptions.IgnoreCase);
                if (text != 0)
                {
                    return Math.Sign(text);
                }
            }
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}
