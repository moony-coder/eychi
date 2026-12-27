using Eychi.Services;

static class Stage53Tests
{
    public static void Run()
    {
        void Check(string name, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name); if (!ok) Environment.ExitCode = 1; }

        // Stage 53: common shapes need no AI
        foreach (var (said, expected) in new[]
        {
            ("To'g'ri burchakli uchburchak chizib ber", "right"),
            ("Teng tomonli uchburchak chiz", "equilateral"),
            ("To'g'ri to'rtburchak chizib bering", "rect"),
            ("Pifagor teoremasini chizib ber", "a² + b² = c²"),
        })
        {
            Check($"Common_shapes_need_no_ai({said} -> {expected})", (LessonSession.Instant(said) ?? "").Contains(expected));
        }

        // Stage 53: YouTube results are read
        var html = "\"videoRenderer\":{\"videoId\":\"abcdefghijk\",\"thumbnail\":{},\"title\":{\"runs\":[{\"text\":\"Ronaldo \\\"Siu\\\"\"}]}";
        var yt = WebTools.ParseYouTube(html);
        Check("YouTube_results_are_read", yt == "Ronaldo \"Siu\" - https://www.youtube.com/watch?v=abcdefghijk\n");

        // Stage 54: room talk is not a task
        Check("Room_talk_is_not_a_task(thank you)", VoiceBrain.IsNoise("Thank you for watching!") == true);
        Check("Room_talk_is_not_a_task(aka)", VoiceBrain.IsNoise("Aka.") == true);
        Check("Room_talk_is_not_a_task(telegram)", VoiceBrain.IsNoise("Telegramni och") == false);

        // Stage 54: teaching requests get the guide tool
        Check("Teaching_requests_get_the_guide_tool", ToolGroups.Pick("Telegramda rasm yuborishni o'rgat").Contains("pixel"));

        // Stage 55: a line graph needs no AI
        Check("A_line_graph_needs_no_ai", (LessonSession.Instant("y = 2x+1 grafigini chizib ber") ?? "").Contains("plot"));
    }
}
