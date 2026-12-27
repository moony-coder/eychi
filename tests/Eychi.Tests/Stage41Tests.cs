using Eychi.Services;

static class Stage41Tests
{
    public static async Task Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }
        Task NoWait(int ms, CancellationToken ct) => Task.CompletedTask;

        var pulse = new UiPulse();
        var next = pulse.Next;
        Check("pulse: quiet at start", !pulse.Busy() && !next.IsCompleted);
        pulse.Signal();
        Check("pulse: an event wakes the waiter", next.IsCompleted && pulse.Busy(5000) && !pulse.Next.IsCompleted);

        Check("settle: events keep it waiting up to the limit", await Settle.WaitAsync(() => new byte[100], 900, default, NoWait, () => true) == 900);
        Check("settle: without events it is as fast as before", await Settle.WaitAsync(() => new byte[100], 900, default, NoWait, () => false) == 250);

        Check("twins: disabled copies are ignored", ActionChecks.Usable(new[] { 1, 2, 3 }, n => n == 2).SequenceEqual([2]));
        Check("twins: two usable stay two", ActionChecks.Usable(new[] { 1, 2 }, _ => true).Count == 2);
        Check("twins: all disabled are still reported", ActionChecks.Usable(new[] { 1, 2 }, _ => false).Count == 2);
        Check("twins: position in words", ActionChecks.Where(10, 10, 0, 0, 300, 300) == "top-left" && ActionChecks.Where(290, 290, 0, 0, 300, 300) == "bottom-right");

        Check("direct text: native field", ActionChecks.MaySetDirectly("Win32", "edit", true, false));
        Check("direct text: never for web, appending or read-only", !ActionChecks.MaySetDirectly("Chrome", "edit", true, false)
            && !ActionChecks.MaySetDirectly("Win32", "edit", false, false) && !ActionChecks.MaySetDirectly("WPF", "edit", true, true));
        Check("direct text: line ends are equal", ActionChecks.SameText("a\r\nb", "a\nb") && !ActionChecks.SameText("a", "b"));

        int looks = 0;
        Check("expect: appears on the third look", await ActionChecks.WaitFor(() => Task.FromResult(++looks == 3), false, 5000, pulse, default, 10) && looks == 3);
        Check("expect: gone", await ActionChecks.WaitFor(() => Task.FromResult(false), true, 100, pulse, default, 10));
        Check("expect: gives up after the limit", !await ActionChecks.WaitFor(() => Task.FromResult(false), false, 100, pulse, default, 10));
        int n = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var wait = ActionChecks.WaitFor(() => Task.FromResult(++n == 2), false, 20000, pulse, default, 10000);
        await Task.Delay(150); pulse.Signal();
        Check("expect: an event wakes it long before the poll", await wait && clock.ElapsedMilliseconds < 5000);
    }
}
