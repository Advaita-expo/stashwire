using System.IO;

namespace DeskSort;

internal static class StartMenuShortcut
{
    private const string LauncherName = "Stashwire.exe";

    public static void Save(string programsFolder, string? executable)
    {
        if (!IsStashwireLauncher(executable) || !File.Exists(executable))
            throw new IOException("Open Stashwire.exe from its extracted folder first.");
        if (!Directory.Exists(programsFolder))
            throw new IOException("Windows did not provide your Start menu Programs folder.");

        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null || Activator.CreateInstance(shellType) is not { } shellObject)
            throw new IOException("The Windows shortcut service is unavailable.");

        dynamic shell = shellObject;
        var shortcutPath = Path.Combine(programsFolder, "Stashwire.lnk");
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        if (File.Exists(shortcutPath))
        {
            string existingTarget = shortcut.TargetPath;
            if (!IsStashwireLauncher(existingTarget))
                throw new IOException("A shortcut named Stashwire already points to another app.");
            if (string.Equals(existingTarget, executable, StringComparison.OrdinalIgnoreCase))
                return;
        }

        shortcut.TargetPath = executable;
        shortcut.WorkingDirectory = Path.GetDirectoryName(executable);
        shortcut.Description = "Stashwire file organizer by bagheeralabs";
        shortcut.Save();
    }

    private static bool IsStashwireLauncher(string? path) =>
        string.Equals(Path.GetFileName(path), LauncherName, StringComparison.OrdinalIgnoreCase);
}
