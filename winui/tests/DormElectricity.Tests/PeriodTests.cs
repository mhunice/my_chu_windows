using System.Globalization;
using MyChu_WinUI.Features.DormElectricity;

internal static class PeriodTests
{
    public static void Run()
    {
        var passed = 0;
        void Test(string name, Action action)
        {
            action(); passed++; Console.WriteLine("PASS period: " + name);
        }
        Test("anchor keeps calendar fields, clears time, uses UTC", () =>
        {
            foreach (var kind in new[] { DateTimeKind.Local, DateTimeKind.Unspecified, DateTimeKind.Utc })
            {
                var period = new ElectricityPeriod(ElectricityScale.Month, new DateTime(2026, 5, 10, 23, 59, 59, kind));
                Equal(Utc(2026, 5, 10), period.Anchor); Equal(DateTimeKind.Utc, period.Anchor.Kind);
                Equal(TimeSpan.Zero, period.Anchor.TimeOfDay);
            }
        });
        Test("every weekday starts Monday, exclusive next Monday", () =>
        {
            for (var day = 4; day <= 10; day++)
            {
                var period = new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 5, day));
                Equal(Utc(2026, 5, 4), period.Start); Equal(Utc(2026, 5, 11), period.End);
                Sequence(Enumerable.Range(4, 7).Select(d => Utc(2026, 5, d)), period.Dates);
                Equal("2026年5月4日—10日", period.Label);
            }
        });
        Test("week spanning month has seven real calendar dates", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 5, 1));
            Equal(Utc(2026, 4, 27), period.Start); Equal(Utc(2026, 5, 4), period.End);
            Equal(7, period.Dates.Count); Equal(Utc(2026, 5, 3), period.Dates[^1]);
            Equal("2026年4月27日—5月3日", period.Label);
            Sequence(new[] { "2026-04", "2026-05" }, period.MonthsThrough(Utc(2026, 5, 1)));
        });
        Test("week spanning year label and month keys", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 1, 1));
            Equal(Utc(2025, 12, 29), period.Start); Equal(Utc(2026, 1, 5), period.End);
            Equal("2025年12月29日—2026年1月4日", period.Label);
            Sequence(new[] { "2025-12", "2026-01" }, period.MonthsThrough(Utc(2026, 1, 2)));
        });
        Test("every month contains every date and excludes next month", () =>
        {
            for (var month = 1; month <= 12; month++)
            {
                var period = new ElectricityPeriod(ElectricityScale.Month, Utc(2026, month, 15));
                Equal(Utc(2026, month, 1), period.Start);
                Equal(period.Start.AddMonths(1), period.End);
                Equal(DateTime.DaysInMonth(2026, month), period.Dates.Count);
                Sequence(Enumerable.Range(1, DateTime.DaysInMonth(2026, month)).Select(day => Utc(2026, month, day)), period.Dates);
                Equal($"2026年{month}月", period.Label);
                Equal(true, period.Dates.All(date => date.Kind == DateTimeKind.Utc));
            }
        });
        Test("February leap-year and century rules", () =>
        {
            foreach (var (year, days) in new[] { (2024, 29), (2025, 28), (2000, 29), (2100, 28) })
            {
                var period = new ElectricityPeriod(ElectricityScale.Month, Utc(year, 2, 10));
                Equal(days, period.Dates.Count); Equal(Utc(year, 2, days), period.Dates[^1]);
                Equal(Utc(year, 3, 1), period.End);
            }
        });
        Test("year has twelve month-first dates, exclusive next January", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Year, Utc(2024, 8, 31));
            Equal(Utc(2024, 1, 1), period.Start); Equal(Utc(2025, 1, 1), period.End);
            Sequence(Enumerable.Range(1, 12).Select(month => Utc(2024, month, 1)), period.Dates);
            Equal("2024年", period.Label);
        });
        Test("MonthsThrough clips current year at current month", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Year, Utc(2026, 12, 31));
            Sequence(new[] { "2026-01", "2026-02", "2026-03", "2026-04", "2026-05" }, period.MonthsThrough(Utc(2026, 5, 1)));
            Equal(0, period.MonthsThrough(Utc(2025, 12, 31)).Count);
            Equal(12, period.MonthsThrough(Utc(2028, 1, 1)).Count);
        });
        Test("MonthsThrough never includes future period or next exclusive month", () =>
        {
            Equal(0, new ElectricityPeriod(ElectricityScale.Month, Utc(2026, 6, 15)).MonthsThrough(Utc(2026, 5, 31)).Count);
            var may = new ElectricityPeriod(ElectricityScale.Month, Utc(2026, 5, 31));
            Sequence(new[] { "2026-05" }, may.MonthsThrough(Utc(2026, 5, 1)));
            Sequence(new[] { "2026-05" }, may.MonthsThrough(Utc(2026, 6, 30)));
            // Week ends exactly June 1: June must not be requested.
            var week = new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 5, 31));
            Equal(Utc(2026, 6, 1), week.End);
            Sequence(new[] { "2026-05" }, week.MonthsThrough(Utc(2026, 6, 1)));
            Sequence(new[] { "2026-04" }, new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 5, 1)).MonthsThrough(Utc(2026, 4, 30)));
        });
        Test("Shifted week crosses year in multiples of seven", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Week, Utc(2026, 1, 1));
            Equal(Utc(2026, 1, 5), period.Shifted(1).Start);
            Equal(Utc(2025, 12, 22), period.Shifted(-1).Start);
            Equal(period.Start.AddDays(21), period.Shifted(3).Start);
            Equal(period.Start, period.Shifted(0).Start);
            Equal(ElectricityScale.Week, period.Shifted(1).Scale);
        });
        Test("Shifted month normalizes month end, crosses year and leap month", () =>
        {
            var january = new ElectricityPeriod(ElectricityScale.Month, Utc(2024, 1, 31));
            Equal(Utc(2024, 2, 1), january.Shifted(1).Anchor); Equal(29, january.Shifted(1).Dates.Count);
            Equal(Utc(2023, 12, 1), january.Shifted(-1).Start);
            Equal(Utc(2025, 1, 1), january.Shifted(12).Start);
            Equal(Utc(2023, 1, 1), january.Shifted(-12).Start);
        });
        Test("Shifted year normalizes leap-day anchor", () =>
        {
            var period = new ElectricityPeriod(ElectricityScale.Year, Utc(2024, 2, 29));
            Equal(Utc(2025, 1, 1), period.Shifted(1).Anchor);
            Equal(Utc(2023, 1, 1), period.Shifted(-1).Start);
            Equal(12, period.Shifted(1).Dates.Count);
        });
        Test("MonthKey remains invariant in non-Gregorian current culture", () =>
        {
            var original = CultureInfo.CurrentCulture;
            try { CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA"); Equal("2026-05", ElectricityPeriod.MonthKey(Utc(2026, 5, 1))); }
            finally { CultureInfo.CurrentCulture = original; }
        });
        Console.WriteLine($"PERIOD RESULT: {passed} passed, 0 failed; pure calendar tests.");
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected <{expected}>, got <{actual}>");
    }
    private static void Sequence<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        if (!expected.SequenceEqual(actual)) throw new Exception("Unexpected sequence: " + string.Join(", ", actual));
    }
}
