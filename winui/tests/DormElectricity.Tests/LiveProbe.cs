using MyChu_WinUI.Features.DormElectricity;

// Explicit opt-in, read-only integration check. Never enumerates rooms and never prints cookies.
internal static class LiveProbe
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 5)
        {
            Console.Error.WriteLine("Usage: --live ROOM_ID BUILDING_INFO METER YYYY-MM");
            return 2;
        }
        var service = new DormElectricitySessionService();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(100));
        int failures = 0;
        try
        {
            var response = await service.ResolveRoomAsync(args[1], args[2], timeout.Token);
            var meters = ElectricityParser.Meters(response);
            Console.WriteLine($"ROOM: meters={meters.Count}, expectedMeterPresent={meters.Any(m => m.Id == args[3])}");
            if (meters.Count == 0 || !meters.Any(m => m.Id == args[3])) failures++;
        }
        catch (Exception ex) { Console.WriteLine("ROOM FAILED: " + ex.Message); failures++; }
        try
        {
            var balance = await service.QueryBalanceAsync(args[3], timeout.Token);
            Console.WriteLine($"BALANCE: total={balance.Total}, kwh={balance.TotalKwh}");
        }
        catch (Exception ex) { Console.WriteLine("BALANCE FAILED: " + ex.Message); failures++; }
        try
        {
            var bill = await service.QueryBillAsync(args[3], args[4], timeout.Token);
            Console.WriteLine($"BILL: start={bill.Start}, end={bill.End}, kwh={bill.Kwh}, amount={bill.Amount}");
            if (bill.Kwh is null || bill.Amount is null) failures++;
        }
        catch (Exception ex) { Console.WriteLine("BILL FAILED: " + ex.Message); failures++; }
        try
        {
            var daily = await service.QueryDailyAsync(args[3], args[4], timeout.Token);
            var valid = daily.Where(d => double.TryParse(d.Kwh, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0).Count();
            Console.WriteLine($"DAILY: rows={daily.Count}, positivePoints={valid}");
            if (valid == 0) failures++;
        }
        catch (Exception ex) { Console.WriteLine("DAILY FAILED: " + ex.Message); failures++; }
        return failures == 0 ? 0 : 1;
    }
}
