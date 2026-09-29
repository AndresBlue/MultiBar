using System.Runtime.InteropServices;
using DataFormats = System.Windows.DataFormats;
using IDataObject = System.Windows.IDataObject;
using ManagedShell.Common.Logging;
using MultiBar.Core.Settings;
using static ManagedShell.Interop.NativeMethods;

namespace MultiBar.Core.Tasks;

/// <summary>
/// Turns what is dragged onto a bar into pins. The Windows 11 Start menu drags shell items
/// ("Shell IDList Array"), not files, so both formats are read.
/// </summary>
public static class ShellDropReader
{
    public const string ShellIdListFormat = "Shell IDList Array";

    private const uint SIGDN_NORMALDISPLAY = 0;
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new() { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
    private static readonly PROPERTYKEY PKEY_Link_TargetParsingPath = new() { fmtid = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };

    public static bool CanRead(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(ShellIdListFormat);

    public static IReadOnlyList<PinnedItem> ReadPins(IDataObject data)
    {
        if (data.GetData(ShellIdListFormat) is MemoryStream idList)
        {
            List<PinnedItem> fromShell = FromIdList(idList.ToArray());
            if (fromShell.Count > 0)
            {
                return fromShell;
            }
        }

        if (data.GetData(DataFormats.FileDrop) is string[] files)
        {
            return files.Where(File.Exists)
                .Select(f => new PinnedItem { Kind = PinnedItemKind.Path, Path = f, DisplayName = Path.GetFileNameWithoutExtension(f) })
                .ToList();
        }

        return Array.Empty<PinnedItem>();
    }

    // CIDA: item count, then offsets of the parent folder's PIDL and each child PIDL
    private static List<PinnedItem> FromIdList(byte[] cida)
    {
        var pins = new List<PinnedItem>();
        if (cida.Length < 8)
        {
            return pins;
        }

        uint count = BitConverter.ToUInt32(cida, 0);
        GCHandle handle = GCHandle.Alloc(cida, GCHandleType.Pinned);
        try
        {
            IntPtr basePtr = handle.AddrOfPinnedObject();
            IntPtr parent = basePtr + (int)BitConverter.ToUInt32(cida, 4);

            for (int i = 1; i <= count && 4 + 4 * i + 4 <= cida.Length; i++)
            {
                IntPtr child = basePtr + (int)BitConverter.ToUInt32(cida, 4 + 4 * i);
                IntPtr full = ILCombine(parent, child);
                try
                {
                    if (FromPidl(full) is PinnedItem pin)
                    {
                        pins.Add(pin);
                    }
                }
                finally
                {
                    ILFree(full);
                }
            }
        }
        catch (Exception e) when (e is COMException or ArgumentException)
        {
            ShellLogger.Warning($"ShellDropReader: Unable to read dropped shell items: {e.Message}");
        }
        finally
        {
            handle.Free();
        }

        return pins;
    }

    private static PinnedItem? FromPidl(IntPtr pidl)
    {
        string? displayName = GetName(pidl, SIGDN_NORMALDISPLAY);
        string? fileSystemPath = GetName(pidl, SIGDN_FILESYSPATH);

        // Classic shortcuts and programs
        if (!string.IsNullOrEmpty(fileSystemPath) && File.Exists(fileSystemPath))
        {
            return new PinnedItem { Kind = PinnedItemKind.Path, Path = fileSystemPath, DisplayName = displayName ?? Path.GetFileNameWithoutExtension(fileSystemPath) };
        }

        // Start menu entries (shell:AppsFolder), including packaged apps
        (string? aumid, string? target) = ReadProperties(pidl);
        if (!string.IsNullOrEmpty(aumid))
        {
            return new PinnedItem
            {
                Kind = PinnedItemKind.AppUserModelId,
                AppUserModelId = aumid,
                Path = target ?? AppIdentity.ResolveKnownFolderAppId(aumid),
                DisplayName = displayName
            };
        }

        return null;
    }

    private static string? GetName(IntPtr pidl, uint sigdn)
    {
        if (SHGetNameFromIDList(pidl, sigdn, out IntPtr name) != 0 || name == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(name);
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    private static (string? AppUserModelId, string? Target) ReadProperties(IntPtr pidl)
    {
        Guid iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromIDList(pidl, 0 /* GPS_DEFAULT */, ref iid, out IPropertyStore? store) != 0 || store == null)
        {
            return (null, null);
        }

        try
        {
            return (GetString(store, PKEY_AppUserModel_ID), GetString(store, PKEY_Link_TargetParsingPath));
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    private static string? GetString(IPropertyStore store, PROPERTYKEY key)
    {
        try
        {
            store.GetValue(ref key, out PropVariant value);
            try
            {
                return value.Value as string is { Length: > 0 } s ? s : null;
            }
            finally
            {
                value.Clear();
            }
        }
        catch (COMException)
        {
            return null;
        }
    }

    [DllImport("shell32.dll")] private static extern IntPtr ILCombine(IntPtr parent, IntPtr child);
    [DllImport("shell32.dll")] private static extern void ILFree(IntPtr pidl);
    [DllImport("shell32.dll")] private static extern int SHGetNameFromIDList(IntPtr pidl, uint sigdn, out IntPtr name);

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreFromIDList(IntPtr pidl, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
}
