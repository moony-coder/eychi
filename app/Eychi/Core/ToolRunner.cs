using System.Text.Json;
namespace Eychi.Services;

/// <summary>
/// Runs ONE tool and turns every way it can go wrong into a text the AI can read (ERROR: … / DENIED: …).
/// Shared by the agent loop and by the batch tool, so a step inside a batch fails exactly like a single call does.
/// </summary>
public static class ToolRunner
{
    public static async Task<string> Run(ToolDef tool, JsonElement args, ToolContext ctx)
    {
        string label;
        try { label = tool.Label(args); } catch (Exception e) when (e is ToolException or InvalidOperationException) { label = tool.Name; }
        int step = ctx.Board.Begin(tool.Name, label);
        var state = StepState.Failed; // also what a cancelled step is left as
        try
        {
            if (ctx.Dry && !DryRun.MayRun(tool.Name))
            {
                lock (ctx.Held) ctx.Held.Add(label);
                state = StepState.Denied; // shown as not run
                return $"DRY RUN: held back, nothing changed. It would: {label}. Go on as if it had worked.";
            }
            var result = await Guarded(tool, args, ctx);
            state = result.StartsWith("DENIED", StringComparison.Ordinal) ? StepState.Denied
                : result.StartsWith("ERROR", StringComparison.Ordinal) || result.Contains("[no-change]", StringComparison.Ordinal) ? StepState.Failed : StepState.Done;
            return result;
        }
        finally { ctx.Board.End(step, state); }
    }

    /// <summary>open_item with a web address that carries data, a mail link or a runnable file can send things out or run code.</summary>
    private static bool CanCarryOut(string tool, JsonElement args)
    {
        if (tool != "open_item" || args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("target", out var t) || t.ValueKind != JsonValueKind.String) return false;
        var s = t.GetString()!.Trim();
        return s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || s.Contains("://", StringComparison.Ordinal) && s.IndexOfAny(['?', '#']) >= 0;
    }

    private static async Task<string> Guarded(ToolDef tool, JsonElement args, ToolContext ctx)
    {
        var info = SkillCatalog.Of(tool.Name);
        try
        {
            // Protection against planted instructions: once outside text has been read in this task, actions that run code,
            // change the user's files or persist into later tasks need a yes, even in "auto".
            if (ctx.ReadOutsideText && Autonomy.Level == Autonomy.Auto && (info.Guarded || CanCarryOut(tool.Name, args)))
                await ctx.Ask(new ApprovalRequest("Confirm: requested after reading outside text", tool.Name, Arg.Cut(args.GetRawText(), 1500), Danger: true));
            if (info.Outside) ctx.ReadOutsideText = true;
            // the same click or drag over and over is a loop (seen in Paint): refuse the fourth one
            var pointed = (ctx.PendingImage != null ? ctx.PendingFrame : ctx.ShownFrame)?.View; // what x,y refer to
            // The guards need the real spot: "mark 1" is a different button on every numbered screenshot.
            var marks = ctx.Marks;
            var spot = args;
            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("mark", out var mk) && mk.ValueKind == JsonValueKind.Number && mk.TryGetInt32(out int id)
                && ScreenText.ResolveMark(marks, id) is { } hit)
            {
                var v = pointed ?? (marks!.ViewX, marks.ViewY, marks.ViewW, marks.ViewH);
                spot = JsonSerializer.SerializeToElement(new
                {
                    x = (hit.Px - v.Item1) * 1000.0 / v.Item3, y = (hit.Py - v.Item2) * 1000.0 / v.Item4,
                    button = args.Str("button", false, 10), @double = args.Bool("double")
                });
            }
            if (tool.Name is "mouse_click" or "mouse_drag")
            {
                var raw = spot.GetRawText();
                var view = ctx.ShownFrame?.View ?? default;
                lock (ctx.Trace)
                {
                    if (ctx.Pointers.Count(p => p.Tool == tool.Name && p.View == view && LoopGuard.SamePointer(p.Args, raw)) >= 3)
                        return "ERROR: you already did this, at the same spot, 3 times in this task. Do not repeat it: try a different way, or ask the user one short question.";
                    ctx.Pointers.Add((tool.Name, raw, view));
                }
            }
            // looking again and again without doing anything is a loop (seen: 9 screenshots in a minute, nothing typed)
            if (tool.Name == "look_screen")
            {
                if (++ctx.LooksInRow > 3) return "ERROR: you looked 3 times without doing anything. Act now, use wait_for if something has not started yet, or tell the user what blocks you.";
            }
            else if (tool.Name is not ("wait" or "wait_for" or "batch")) ctx.LooksInRow = 0;
            ctx.StableArgs = null;
            bool desk = HandsOff.SendsInput(tool.Name);
            if (desk)
            {
                await ctx.Hands.WaitUntilFree(ctx.Ct, () => ctx.Log?.Write("paused", $"you are using the mouse or keyboard; {tool.Name} waits"));
                ctx.Hands.Acting();
            }
            string result;
            var before = LoopGuard.Watches(tool.Name, args) ? LoopGuard.Peek() : null;
            try
            {
                result = LoopGuard.Mark(tool.Name, await Task.Run(() => tool.Run(args, ctx), ctx.Ct));
                if (before != null)
                {
                    if (tool.Name == "press_keys") await Task.Delay(LoopGuard.KeySettleMs, ctx.Ct); // mouse tools already waited
                    if (LoopGuard.Peek() is { } after) result = LoopGuard.Judge(tool.Name, spot, before, after, pointed ?? before.View, result);
                }
            }
            finally { if (desk) ctx.Hands.Acted(); }
            // after any action the old numbers may point somewhere else: they are good for one step only
            if (marks != null && ReferenceEquals(ctx.Marks, marks) && !DoneCheck.Looks.Contains(tool.Name) && tool.Name != "mouse_move") ctx.Marks = null;
            lock (ctx.Trace) ctx.Trace.Add((tool.Name, ctx.StableArgs ?? args.GetRawText(), result));
            // Whatever the catalog says: a result that is marked as written by others, or a screenshot, is outside text.
            // File listings are left out on purpose, or every "tidy this folder" would ask for each move.
            if (tool.Name is not ("list_folder" or "find_files")
                && (ctx.PendingImage != null || result.Contains(FileTools.UntrustedMark, StringComparison.Ordinal)))
                ctx.ReadOutsideText = true;
            return result;
        }
        catch (DeniedException e) { lock (ctx.Trace) ctx.Trace.Add((tool.Name, args.GetRawText(), "DENIED")); ctx.Log?.Write("denied", tool.Name); return e.Message; }
        catch (ToolException e) { lock (ctx.Trace) ctx.Trace.Add((tool.Name, args.GetRawText(), "ERROR")); ctx.Log?.Write("error", $"{tool.Name}: {e.Message}");
            var same = tool.Name + "|" + e.Message;
            ctx.SameErrors = same == ctx.LastError ? ctx.SameErrors + 1 : 1; ctx.LastError = same;
            return "ERROR: " + e.Message + (ctx.SameErrors >= 2 ? " This is the same error again: do not repeat the call unchanged. Change the arguments or use another way." : ""); }
        catch (OperationCanceledException) when (ctx.Ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or System.Security.SecurityException or NotSupportedException or ArgumentException or System.Xml.XmlException)
        {
            ctx.Log?.Write("error", $"{tool.Name}: {e.GetType().Name}: {e.Message}");
            lock (ctx.Trace) ctx.Trace.Add((tool.Name, args.GetRawText(), "ERROR"));
            return $"ERROR: {e.GetType().Name}: {e.Message}";
        }
        catch (Exception e) when (e is not OperationCanceledException || !ctx.Ct.IsCancellationRequested)
        {
            // Whatever else a tool throws (network, COM, Win32, a bug of ours) must end that one tool call, never the whole task or the app.
            lock (ctx.Trace) ctx.Trace.Add((tool.Name, args.GetRawText(), "ERROR"));
            CrashLog.Write(e);
            ctx.Log?.Write("error", $"{tool.Name}: {e.GetType().Name}: {e.Message}");
            return e is OperationCanceledException or TimeoutException
                ? "ERROR: the tool timed out. Try a different approach or tell the user."
                : $"ERROR: the tool failed ({e.GetType().Name}: {e.Message}). Try a different approach or tell the user honestly.";
        }
    }
}
