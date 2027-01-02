namespace MultiBar.Core.Services;

public enum AltTabAction
{
    /// <summary>Not ours: let Windows have the key.</summary>
    Pass,

    /// <summary>Keep the key from everyone, with nothing else to do.</summary>
    Swallow,

    Next,
    Previous,

    /// <summary>Alt was released: switch to the selected window (the release itself still goes to Windows).</summary>
    Commit,

    Cancel
}

/// <summary>
/// Decides what each key does for MultiBar's Alt+Tab, from the first Tab until Alt is released.
/// </summary>
public sealed class AltTabKeys
{
    private const int VK_TAB = 0x09, VK_MENU = 0x12, VK_ESCAPE = 0x1B;
    private const int VK_LEFT = 0x25, VK_UP = 0x26, VK_RIGHT = 0x27, VK_DOWN = 0x28;
    private const int VK_LMENU = 0xA4, VK_RMENU = 0xA5;

    private readonly Func<bool> _shouldTakeOver;

    /// <param name="shouldTakeOver">Asked on the first Tab: false leaves this Alt+Tab to Windows.</param>
    public AltTabKeys(Func<bool> shouldTakeOver)
    {
        _shouldTakeOver = shouldTakeOver;
    }

    public bool Active { get; private set; }

    public AltTabAction Handle(int key, bool down, bool alt, bool ctrl, bool shift)
    {
        if (!Active)
        {
            // Ctrl+Alt+Tab is Windows' switcher that stays open (and AltGr reports Ctrl+Alt)
            if (key != VK_TAB || !down || !alt || ctrl || !_shouldTakeOver())
            {
                return AltTabAction.Pass;
            }

            Active = true;
        }

        switch (key)
        {
            case VK_MENU or VK_LMENU or VK_RMENU when !down:
                Active = false;
                return AltTabAction.Commit;
            case VK_ESCAPE when down:
                Active = false;
                return AltTabAction.Cancel;
            case VK_TAB when down:
                return shift ? AltTabAction.Previous : AltTabAction.Next;
            case VK_RIGHT or VK_DOWN when down:
                return AltTabAction.Next;
            case VK_LEFT or VK_UP when down:
                return AltTabAction.Previous;
            case VK_TAB or VK_ESCAPE or VK_LEFT or VK_UP or VK_RIGHT or VK_DOWN:
                return AltTabAction.Swallow;
            default:
                return AltTabAction.Pass;
        }
    }

    /// <summary>Ends the current Alt+Tab from outside (a preview was clicked, or Alt's release was missed).</summary>
    public void End() => Active = false;
}
