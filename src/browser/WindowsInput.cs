using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal sealed class WindowsInput : IDisposable {
    private readonly AutoResetEvent started = new AutoResetEvent(false);
    private readonly Thread ui;
    private readonly ConcurrentQueue<string[]> batches = new ConcurrentQueue<string[]>();
    private volatile bool dropZoneActive;

    public WindowsInput() {
        // These windows are constructed on and belong to the dedicated STA.
        ui = new Thread(Run) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        started.WaitOne();
    }

    private Form dialogOwner;
    private DropTarget dropTarget;
    private DateTime dropZoneArmedAt;
    private DateTime mouseReleasedAt;
    private bool pointerEntered;

    private void Run() {
        using (dialogOwner = new Form {
            ShowInTaskbar = false, Opacity = 0, TopMost = true,
            FormBorderStyle = FormBorderStyle.FixedToolWindow, Width = 1, Height = 1
        })
        using (dropTarget = new DropTarget())
        using (var watcher = new System.Windows.Forms.Timer { Interval = 40 }) {
            DragEventHandler acceptFiles = (sender, args) => {
                if (args.Data.GetDataPresent(DataFormats.FileDrop)) args.Effect = DragDropEffects.Copy;
            };
            dropTarget.DragEnter += acceptFiles;
            dropTarget.DragOver += acceptFiles;
            dropTarget.DragDrop += (sender, args) => {
                var paths = args.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) batches.Enqueue(paths);
                HideDropZone();
            };
            watcher.Tick += (sender, args) => WatchDropZone();
            watcher.Start();
            var handle = dialogOwner.Handle;
            started.Set();
            Application.Run();
        }
    }

    public bool DropZoneActive { get { return dropZoneActive || !batches.IsEmpty; } }

    public bool TryTakeDrop(out string[] paths) { return batches.TryDequeue(out paths); }

    public void ArmDropZone(int left, int top, int width, int height) {
        dialogOwner.Invoke((Action)(() => {
            if (dropZoneActive || !DragButtonDown()) return;
            if (width < 1 || width > 4096 || height < 1 || height > 4096
                    || Math.Abs((long)left) > 4096 || Math.Abs((long)top) > 4096) return;
            var cursor = Cursor.Position;
            var bounds = new Rectangle(cursor.X + left, cursor.Y + top, width, height);
            IntPtr browser = GetAncestor(WindowFromPoint(cursor), 2); // GA_ROOT
            Rectangle window;
            if (browser == IntPtr.Zero || !TryGetWindowBounds(browser, out window)) return;
            bounds.Intersect(window);
            if (bounds.IsEmpty || bounds.Width == 0 || bounds.Height == 0) return;
            dropTarget.Bounds = bounds;
            pointerEntered = bounds.Contains(cursor);
            mouseReleasedAt = DateTime.MinValue;
            dropZoneArmedAt = DateTime.UtcNow;
            dropTarget.Show();
            dropZoneActive = true;
        }));
    }

    private void WatchDropZone() {
        if (!dropZoneActive) return;
        var now = DateTime.UtcNow;
        if (!DragButtonDown()) {
            if (mouseReleasedAt == DateTime.MinValue) mouseReleasedAt = now;
            if (now - mouseReleasedAt > TimeSpan.FromMilliseconds(160)) HideDropZone();
            return;
        }
        mouseReleasedAt = DateTime.MinValue;
        if (dropTarget.Bounds.Contains(Cursor.Position)) {
            pointerEntered = true;
        } else if (pointerEntered || now - dropZoneArmedAt > TimeSpan.FromSeconds(2)) {
            HideDropZone();
        }
    }

    private void HideDropZone() {
        dropTarget.Hide();
        dropZoneActive = false;
    }

    private static bool DragButtonDown() {
        return (GetAsyncKeyState(1) & 0x8000) != 0
        || (GetAsyncKeyState(2) & 0x8000) != 0;
    }

    private static bool TryGetWindowBounds(IntPtr handle, out Rectangle bounds) {
        NativeRectangle rect;
        bool found = GetWindowRect(handle, out rect);
        bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        return found;
    }

    private sealed class DropTarget : Form {
        public DropTarget() {
            ShowInTaskbar = false;
            TopMost = true;
            AllowDrop = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            // Windows ignores hit testing on fully transparent layered pixels.
            Opacity = 0.01;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams {
            get {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return parameters;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRectangle bounds);

    public static void EnablePerMonitorDpi() {
        try {
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // PER_MONITOR_AWARE_V2
        } catch (EntryPointNotFoundException) {
            SetProcessDPIAware();
        }
    }

    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    public string[] PickFiles() {
        return (string[])dialogOwner.Invoke((Func<string[]>)(() => {
            using (var picker = new OpenFileDialog {
                Multiselect = true, Title = "Add files to Episode Renamer", RestoreDirectory = true
            }) {
                dialogOwner.Show();
                dialogOwner.Activate();
                try { return picker.ShowDialog(dialogOwner) == DialogResult.OK ? picker.FileNames : new string[0]; }
                finally { dialogOwner.Hide(); }
            }
        }));
    }

    public string PickFolder() {
        return (string)dialogOwner.Invoke((Func<string>)(() => {
            dialogOwner.Show();
            var dialog = (IFileDialog)new FileOpenDialog();
            try {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | 0x20 | 0x40); // FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM
                dialog.SetTitle("Episode Renamer - Choose a folder");
                int result = dialog.Show(dialogOwner.Handle);
                if (result == unchecked((int)0x800704C7)) return null;
                Marshal.ThrowExceptionForHR(result);
                IShellItem item;
                dialog.GetResult(out item);
                try {
                    string path;
                    item.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
                    return path;
                } finally { Marshal.ReleaseComObject(item); }
            } finally {
                Marshal.ReleaseComObject(dialog);
                dialogOwner.Hide();
            }
        }));
    }

    public void Dispose() {
        dialogOwner.Invoke((Action)Application.ExitThread);
        ui.Join();
        started.Dispose();
    }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog {}

    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog {
        [PreserveSig] int Show(IntPtr window);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder();
        void SetFolder();
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem {
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint type, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
