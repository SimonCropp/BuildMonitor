public static class ModuleInitializer
{
    [ModuleInitializer]
    public static void Initialize()
    {
        VerifierSettings.AddExtraSettings(_ => _.OmitTrailingIndentSpace = true);
        VersionReader.VersionString = "TheVersion";
        // Looser than the WinForms baselines: these come from CI rasterisers.
        VerifierSettings.UseSsimForPng(0.999);
        VerifierSettings.Inline(maxLines: 30, applyMaxLinesToExisting: true);
    }
}
