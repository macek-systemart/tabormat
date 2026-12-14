namespace Tabormat.Application.Demo;

/// <summary>Whether this instance is the public demo (<c>Demo:Enabled</c>, <see cref="Settings.DemoSettings"/>); fixed for the life of the process.</summary>
public interface IDemoMode
{
    bool IsEnabled { get; }
}
