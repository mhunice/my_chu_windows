using System.Globalization;

namespace MyChu_WinUI.Features.DormElectricity;

public enum ElectricityScale { Week, Month, Year }

/// <summary>Calendar dates represented by UTC fields, not converted instants. End is exclusive.</summary>
public sealed record ElectricityPeriod
{
    public ElectricityPeriod(ElectricityScale scale, DateTime anchor)
    {
        Scale = scale;
        Anchor = new DateTime(anchor.Year, anchor.Month, anchor.Day, 0, 0, 0, DateTimeKind.Utc);
    }

    public ElectricityScale Scale { get; }
    public DateTime Anchor { get; }
    public DateTime Start => Scale switch
    {
        ElectricityScale.Week => Anchor.AddDays(-(((int)Anchor.DayOfWeek + 6) % 7)),
        ElectricityScale.Month => Utc(Anchor.Year, Anchor.Month),
        ElectricityScale.Year => Utc(Anchor.Year, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(Scale)),
    };
    public DateTime End => Scale switch
    {
        ElectricityScale.Week => Start.AddDays(7),
        ElectricityScale.Month => Start.AddMonths(1),
        ElectricityScale.Year => Start.AddYears(1),
        _ => throw new ArgumentOutOfRangeException(nameof(Scale)),
    };
    public string Key => $"{Scale.ToString().ToLowerInvariant()}:{Start:O}";
    public static string MonthKey(DateTime date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public string Label
    {
        get
        {
            var start = Start;
            if (Scale == ElectricityScale.Year) return $"{start.Year}年";
            if (Scale == ElectricityScale.Month) return $"{start.Year}年{start.Month}月";
            var last = End.AddDays(-1);
            var suffix = last.Year != start.Year ? $"{last.Year}年{last.Month}月{last.Day}日"
                : last.Month != start.Month ? $"{last.Month}月{last.Day}日" : $"{last.Day}日";
            return $"{start.Year}年{start.Month}月{start.Day}日—{suffix}";
        }
    }

    public List<DateTime> Dates
    {
        get
        {
            var result = new List<DateTime>();
            for (var date = Start; date < End; date = Scale == ElectricityScale.Year ? date.AddMonths(1) : date.AddDays(1))
                result.Add(date);
            return result;
        }
    }

    public List<string> MonthsThrough(DateTime today)
    {
        var result = new List<string>();
        var last = Utc(today.Year, today.Month);
        for (var date = Utc(Start.Year, Start.Month); date < End && date <= last; date = date.AddMonths(1))
            result.Add(MonthKey(date));
        return result;
    }

    public ElectricityPeriod Shifted(int delta) => new(Scale, Scale switch
    {
        ElectricityScale.Week => Start.AddDays(7d * delta),
        ElectricityScale.Month => Start.AddMonths(delta),
        ElectricityScale.Year => Start.AddYears(delta),
        _ => throw new ArgumentOutOfRangeException(nameof(Scale)),
    });

    private static DateTime Utc(int year, int month) => new(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
}
