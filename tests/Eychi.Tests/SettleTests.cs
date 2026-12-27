using Eychi.Services;

static class SettleTests
{
    public static async Task Run()
    {
        Task NoWait(int ms, CancellationToken ct) => Task.CompletedTask;
        byte[] Frame(byte v) => Enumerable.Repeat(v, 100).ToArray();
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }

        Check("still screen continues early", await Settle.WaitAsync(() => Frame(10), 900, default, NoWait) == 250);
        int n = 0;
        Check("moving screen stops at the limit", await Settle.WaitAsync(() => Frame((byte)(n++ % 2 * 200)), 900, default, NoWait) == 900);
        int m = 0;
        Check("waits for the change to finish", await Settle.WaitAsync(() => Frame((byte)(Math.Min(m++, 4) * 40)), 900, default, NoWait) == 450);
        Check("no picture waits the full time", await Settle.WaitAsync(() => null, 900, default, NoWait) == 900);
    }
}
