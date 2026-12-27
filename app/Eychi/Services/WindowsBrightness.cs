namespace Eychi.Services;

/// <summary>
/// Direct in-process WMI hardware brightness control via built-in WbemScripting.SWbemLocator COM (zero NuGet, zero powershell.exe spawn).
/// </summary>
public sealed class WindowsBrightness : IBrightness
{
    private static dynamic ConnectWmi()
    {
        var t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")
            ?? throw new ToolException("WMI brightness interface is unavailable on this PC.");
        dynamic locator = Activator.CreateInstance(t)!;
        return locator.ConnectServer(".", @"root\wmi");
    }

    public int Level
    {
        get
        {
            dynamic svc = ConnectWmi();
            dynamic items = svc.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = True");
            foreach (dynamic item in items)
            {
                // Use Properties_.Item(...) instead of direct dynamic member access (SWbemObject rejects item.CurrentBrightness with 0x80004005).
                object val = item.Properties_.Item("CurrentBrightness").Value;
                return Math.Clamp(Convert.ToInt32(val), 0, 100);
            }
            throw new ToolException("No internal monitor brightness control found.");
        }
        set
        {
            int target = Math.Clamp(value, 0, 100);
            dynamic svc = ConnectWmi();
            dynamic items = svc.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = True");
            bool any = false;
            foreach (dynamic item in items)
            {
                // Use ExecMethod_ with explicit InParameters instead of late-bound (uint, byte) call (avoids COM Type mismatch 0x80041005).
                dynamic method = item.Methods_.Item("WmiSetBrightness");
                dynamic inParams = method.InParameters.SpawnInstance_();
                inParams.Properties_.Item("Timeout").Value = 1;
                inParams.Properties_.Item("Brightness").Value = target;
                item.ExecMethod_("WmiSetBrightness", inParams);
                any = true;
            }
            if (!any) throw new ToolException("This display does not allow software brightness control.");
        }
    }
}
