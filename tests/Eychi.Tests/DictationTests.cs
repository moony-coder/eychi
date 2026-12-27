using Eychi.Services;

static class DictationTests
{
    public static void Run()
    {
        short[] Sound(int ms, int amp) => Enumerable.Range(0, ms * 16).Select(i => (short)(i % 2 == 0 ? amp : -amp)).ToArray();
        DictationState Feed(DictationEndpoint d, int ms, int amp)
        {
            var state = DictationState.Listening;
            foreach (var chunk in Sound(ms, amp).Chunk(480)) state = d.Feed(chunk);
            return state;
        }
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL dictation: " + name); Console.WriteLine("ok  dictation: " + name); }

        var a = new DictationEndpoint();
        Feed(a, 500, 30);
        Check(Feed(a, 1500, 5000) == DictationState.Listening, "keeps listening while speaking");
        Check(Feed(a, 600, 30) == DictationState.Listening, "a short pause does not stop it");
        Feed(a, 800, 5000);
        Check(Feed(a, 1300, 30) == DictationState.Finished, "finishes after a real pause");
        Check(a.Audio.Length >= 4200 * 16, "keeps all the audio up to the end of the pause"); // 3400 ms of talk and gaps + the 900 ms closing pause
        Check(Feed(new DictationEndpoint(), 7100, 30) == DictationState.NoSpeech, "gives up when nothing is said");
        Check(Feed(new DictationEndpoint(), 21000, 5000) == DictationState.Finished, "stops at the time limit");
    }
}
