using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinRT;

namespace Skalda.UI.WinUI.Services;

/// <summary>
/// Integrates with native Windows Share / Nearby Share (Bluetooth / Wi-Fi Direct) via <c>IDataTransferManagerInterop</c>
/// for unpackaged WinUI 3 desktop windows.
/// </summary>
internal static class WindowsShareService
{
    private static readonly Guid DataTransferManagerIid = new("a5caee9b-8708-49d1-8d36-67d25a8da00c");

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
        var dtm = MarshalInterface<DataTransferManager>.FromAbi(ptr);

        void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
        {
            sender.DataRequested -= OnDataRequested;
            var request = args.Request;
            request.Data.Properties.Title = string.IsNullOrWhiteSpace(title) ? "Skalda" : title;
            request.Data.Properties.Description = description;
            request.Data.SetStorageItems([storageFile]);
        }

        dtm.DataRequested += OnDataRequested;
        interop.ShowShareUIForWindow(hwnd);
    }
}
