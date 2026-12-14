namespace Tabormat.Frontend.Components.Setup;

/// <summary>The classes the steps of the first-run wizard share (the buttons are the ones of the sign-in pages).</summary>
internal static class SetupStyles
{
    public const string PrimaryButton =
        "h-12 px-6 rounded-lg bg-primary text-on-primary font-semibold text-base cursor-pointer hover:bg-primary/90 " +
        "focus:ring-2 focus:ring-primary focus:ring-offset-2 transition-all inline-flex items-center justify-center gap-2 " +
        "disabled:opacity-50 disabled:cursor-not-allowed";

    public const string SecondaryButton =
        "h-12 px-6 rounded-lg border border-border bg-bg-card text-text-primary font-semibold text-base cursor-pointer hover:bg-bg-page " +
        "focus:ring-2 focus:ring-primary focus:ring-offset-2 transition-all inline-flex items-center justify-center gap-2 " +
        "disabled:opacity-50 disabled:cursor-not-allowed";

    public const string Spinner = "inline-block size-4 border-2 border-current/30 border-t-current rounded-full animate-spin";
}
