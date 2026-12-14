namespace MatportLauncher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // The play script's output is read back (MainForm.LaunchMatport) in the console's OEM code
        // page (850 in Brazil), which .NET only has with the code pages provider.
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        // The runtime was VIctory before it was BRAVIce: its folder of shaders, caches and saves moves first.
        Compat.AdoptOldNames();
        ApplicationConfiguration.Initialize();
        Application.Run(new WebLauncherForm());
    }
}
