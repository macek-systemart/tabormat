namespace Tabormat.Frontend.Components.Organizer.Inbox;

/// <summary>The classes the dialogs of the mailbox share (UX review E3).</summary>
public static class InboxStyles
{
    /// <summary>
    /// A radio button in the colours of the application, like the radios of the mail settings and the refund: @tailwindcss/forms draws a radio
    /// by itself (its blue <c>currentColor</c>, a white disc in the dark theme), so <c>accent-*</c> has no effect on it.
    /// </summary>
    public const string Radio =
        "size-4 shrink-0 text-primary-strong bg-white dark:bg-white/10 border-gray-300 dark:border-white/20 focus:ring-2 focus:ring-primary cursor-pointer";

    /// <summary>A checkbox of the list of the mailbox: the same box as <c>Checkbox</c>, which has a label of its own and so cannot stand in a row.</summary>
    public const string Checkbox =
        "size-4 shrink-0 rounded text-primary-strong bg-white dark:bg-white/10 border-gray-300 dark:border-white/20 focus:ring-2 focus:ring-primary cursor-pointer";

    /// <summary>A select of a form in a dialog: as wide as its field, unlike the select of a filter bar (which is only as wide as its text).</summary>
    public const string DialogSelect =
        "appearance-none w-full h-12 pl-4 pr-10 rounded-lg bg-bg-input border border-border-input text-text-primary text-sm font-medium truncate focus:ring-2 focus:ring-primary focus:border-primary-strong focus:outline-none cursor-pointer";
}
