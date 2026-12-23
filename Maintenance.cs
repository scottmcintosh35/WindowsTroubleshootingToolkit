using System.IO;
using System.Linq;

namespace WindowsTroubleshootingToolkit;

// Never rely solely on editable catalog flags. Recheck the resolved argument
// list as well, including later steps of a chained custom command.
internal static class Maintenance
{
    private static string Normalize(string command) =>
        string.Join(" ", command.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    public static bool Legacy(string command) => Normalize(command) is
        "sfc /scannow" or "dism /online /cleanup-image /restorehealth" or "chkdsk {drive}";

    public static bool Admin(string command) => Normalize(command).Split(' ')[0] is
        "dism" or "sfc" or "pnputil" or "vssadmin" || Normalize(command) is "powercfg /requests" or "ipconfig /flushdns";

    public static bool Change(string command) => Normalize(command) switch
    {
        "sfc /verifyonly" or "dism /online /cleanup-image /checkhealth" or
        "dism /online /cleanup-image /scanhealth" or "dism /online /cleanup-image /analyzecomponentstore" or
        "pnputil /enum-devices /problem" or "vssadmin list writers" or "powercfg /requests" => false,
        _ => Admin(command)
    };

    private static string Resolved(CommandStep step) =>
        Path.GetFileNameWithoutExtension(step.FileName) + " " + string.Join(" ", step.Arguments);

    public static bool Admin(CommandStep step) => Admin(Resolved(step));
    public static bool Change(CommandStep step) => Change(Resolved(step));
}
