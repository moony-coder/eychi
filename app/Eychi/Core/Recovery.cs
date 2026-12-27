namespace Eychi.Services;

/// <summary>
/// A click that did nothing may be done a second way, but ONLY when Windows can prove it did nothing: the checkbox is still unchanged,
/// the tab still not selected, the list still closed. A plain button is never pressed twice (it may have sent, paid or added something
/// without any visible change). Native apps only: web pages update late, and a second toggle would undo the first.
/// </summary>
public static class Recovery
{
    public enum Way { None, Toggle, Select, Expand }

    public static Way For(string action, string role)
    {
        if (action == "toggle" || (action == "click" && role == "checkbox")) return Way.Toggle;
        if (action == "select" || (action == "click" && role is "radio" or "tab")) return Way.Select;
        if (action == "expand" || (action == "click" && role == "dropdown")) return Way.Expand;
        return Way.None;
    }

    public static bool Retry(Way way, string? framework, string? before, string? after) =>
        framework is "Win32" or "WinForm" or "WPF" && before != null && before == after && way switch
        {
            Way.Toggle => true,
            Way.Select => after == "unselected",
            Way.Expand => after == "collapsed",
            _ => false
        };
}
