using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage;
using WinRT;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Integrates with native Windows Share / Nearby Share (Bluetooth / Wi-Fi Direct) via <c>IDataTransferManagerInterop</c>
/// for unpackaged WinUI 3 desktop windows, releasing raw COM pointers and preventing stale handler accumulation.
/// </summary>
internal static class WindowsShareService
{
    private static readonly Guid DataTransferManagerIid = new("a5caee9b-8708-49d1-8d36-67d25a8da00c");
    private static readonly Lock HandlerGate = new();
    private static readonly Dictionary<IntPtr, (DataTransferManager Dtm, TypedEventHandler<DataTransferManager, DataRequestedEventArgs> Handler)> ActiveHandlers = [];

    [ComImport]
    [Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    public static async Task ShareFileAsync(IntPtr hwnd, string filePath, string title, string description)
    {
        if (hwnd == IntPtr.Zero || !File.Exists(filePath)) return;

        var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
        var interop = DataTransferManager.As<IDataTransferManagerInterop>();
        var iid = DataTransferManagerIid;
        var ptr = interop.GetForWindow(hwnd, ref iid);
        DataTransferManager dtm;
        try
        {
            dtm = MarshalInterface<DataTransferManager>.FromAbi(ptr);
        }
        finally
        {
            if (ptr != IntPtr.Zero) Marshal.Release(ptr);
        }

        TypedEventHandler<DataTransferManager, DataRequestedEventArgs>? handler = null;
        handler = (sender, args) =>
        {
            lock (HandlerGate)
            {
                if (ActiveHandlers.TryGetValue(hwnd, out var current) && current.Handler == handler)
                    ActiveHandlers.Remove(hwnd);
            }
            sender.DataRequested -= handler;
            var request = args.Request;
            request.Data.Properties.Title = string.IsNullOrWhiteSpace(title) ? "Skalda" : title;
            request.Data.Properties.Description = description;
            request.Data.SetStorageItems([storageFile]);
        };

        lock (HandlerGate)
        {
            if (ActiveHandlers.Remove(hwnd, out var prev))
                prev.Dtm.DataRequested -= prev.Handler;
            ActiveHandlers[hwnd] = (dtm, handler);
        }

        dtm.DataRequested += handler;
        interop.ShowShareUIForWindow(hwnd);
    }
}
