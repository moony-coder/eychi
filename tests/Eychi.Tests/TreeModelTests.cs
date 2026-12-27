using Eychi.Services;

public static class TreeModelTests
{
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) Environment.ExitCode = 1; }
    static RawControl C(string role, string name, double x, double y, bool focus = false) => new(role, name, x, y, 80, 24, true, focus, null);

    public static void Run()
    {
        var book = new RefBook();
        var page1 = new[] { C("edit", "Message", 20, 400), C("button", "Send", 300, 400), C("link", "Help", 20, 10), C("button", "OK", 50, 200), C("button", "OK", 250, 200) };
        var s1 = TreeModel.Shape(page1, book, null, 90);
        Check(s1.Select(c => c.Name).SequenceEqual(["Help", "OK", "OK", "Message", "Send"]), "order: top to bottom, left to right");
        Check(s1.Select(c => c.Ref).Distinct().Count() == 5, "two buttons named OK get two different refs");
        var send = s1.First(c => c.Name == "Send").Ref;

        // a banner appears at the top: everything shifts down in reading order, but numbers must not change
        var page2 = page1.Append(C("button", "Accept cookies", 10, 0)).ToArray();
        var s2 = TreeModel.Shape(page2, book, null, 90);
        Check(s2.First(c => c.Name == "Send").Ref == send, "refs are stable when new controls appear before them");
        Check(s2[0].Name == "Accept cookies" && s2[0].Ref != send, "the new control gets a new number");

        // asking for 'send' only must not renumber
        var filtered = TreeModel.Shape(page2, book, "send", 90);
        Check(filtered.Count == 1 && filtered[0].Ref == send, "filter keeps the same ref");
        Check(TreeModel.Shape(page2, book, "button", 90).All(c => c.Role == "button"), "filter by role");

        // two reports of the same control at the same place are one control
        var twice = TreeModel.Shape([C("button", "Save", 100, 100), C("button", "Save", 101, 101)], new RefBook(), null, 90);
        Check(twice.Count == 1, "duplicates at the same place merged");
        Check(TreeModel.Shape(Enumerable.Range(0, 300).Select(i => C("item", "row " + i, 0, i * 30)), new RefBook(), null, 90).Count == 90, "limit respected");

        // a different window starts numbering again
        book.Reset();
        Check(TreeModel.Shape(page1, book, null, 90).First().Ref == "e1", "reset restarts at e1");

        // diff
        var keys1 = s2.Select(c => c.Key).ToList();
        var same = TreeModel.Diff(keys1, "Chat", "[edit] Message", s2, "Chat");
        Check(same.Contains("[no-change]"), "diff: nothing changed -> [no-change]");
        var after = page2.Where(c => c.Name != "Accept cookies").Append(C("button", "Stop", 400, 400)).ToArray();
        var s3 = TreeModel.Shape(after, book, null, 90);
        var d = TreeModel.Diff(keys1, "Chat", "", s3, "Chat - new");
        Check(!d.Contains("[no-change]") && d.Contains("New:") && d.Contains("Stop") && d.Contains("Gone:") && d.Contains("Accept cookies") && d.Contains("Window title now"), "diff: new, gone and title change reported");
        var f = TreeModel.Diff(s3.Select(c => c.Key).ToList(), "A", "", TreeModel.Shape([C("edit", "Message", 20, 400, true)], new RefBook(), null, 9), "A");
        Check(f.Contains("Focus:"), "diff: focus change reported");
        Check(TreeModel.Squash("  a \n  b\t c ", 50) == "a b c" && TreeModel.Squash(new string('x', 200), 10).Length == 11, "squash: whitespace and length");
    }
}
