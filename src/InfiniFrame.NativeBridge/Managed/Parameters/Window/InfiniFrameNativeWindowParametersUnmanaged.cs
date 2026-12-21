// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;

namespace InfiniFrame.NativeBridge.Parameters.Window;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[StructLayout(LayoutKind.Sequential)]
internal struct InfiniFrameNativeWindowParametersUnmanaged {
    // Content strings
    internal IntPtr StartString;
    internal IntPtr StartUrl;

    // Window identity / appearance strings
    internal IntPtr Title;
    internal IntPtr WindowIconFile;
    internal IntPtr TemporaryFilesPath;
    internal IntPtr UserAgent;
    internal IntPtr BrowserControlInitParameters;
    internal IntPtr DefaultNotificationIcon;

    // Runtime configuration
    internal int RemoteDebuggingPort;

    // Parent window
    internal IntPtr NativeParent;
    internal IntPtr ApplicationInstance;

    // Event callbacks
    internal IntPtr ClosingHandler;
    internal IntPtr ClosedHandler;
    internal IntPtr FocusInHandler;
    internal IntPtr FocusOutHandler;
    internal IntPtr ResizedHandler;
    internal IntPtr MaximizedHandler;
    internal IntPtr RestoredHandler;
    internal IntPtr MinimizedHandler;
    internal IntPtr MovedHandler;
    internal IntPtr WebMessageReceivedHandler;
    internal IntPtr DebugEventHandler;

    // Custom scheme support
    internal IntPtr CustomSchemeNames0;
    internal IntPtr CustomSchemeNames1;
    internal IntPtr CustomSchemeNames2;
    internal IntPtr CustomSchemeNames3;
    internal IntPtr CustomSchemeNames4;
    internal IntPtr CustomSchemeNames5;
    internal IntPtr CustomSchemeNames6;
    internal IntPtr CustomSchemeNames7;
    internal IntPtr CustomSchemeNames8;
    internal IntPtr CustomSchemeNames9;
    internal IntPtr CustomSchemeNames10;
    internal IntPtr CustomSchemeNames11;
    internal IntPtr CustomSchemeNames12;
    internal IntPtr CustomSchemeNames13;
    internal IntPtr CustomSchemeNames14;
    internal IntPtr CustomSchemeNames15;
    internal IntPtr CustomSchemeRegistrationOptionsJson;
    internal IntPtr CustomSchemeHandler;
    internal IntPtr NavigationStartingHandler;

    // Drag-and-drop
    internal IntPtr DragDropHandler;
    internal byte DragDropEnabled;

    // Window geometry
    internal int Left;
    internal int Top;
    internal int Width;
    internal int Height;
    internal int Zoom;
    internal int MinWidth;
    internal int MinHeight;
    internal int MaxWidth;
    internal int MaxHeight;

    // Behavior flags
    internal byte CenterOnInitialize;
    internal byte Chromeless;
    internal byte Transparent;
    internal byte ContextMenuEnabled;
    internal byte ZoomEnabled;
    internal byte DevToolsEnabled;
    internal byte WebInspectorEnabled;
    internal byte FullScreen;
    internal byte Maximized;
    internal byte Minimized;
    internal byte Resizable;
    internal byte Topmost;
    internal byte UseOsDefaultLocation;
    internal byte UseOsDefaultSize;
    internal byte GrantBrowserPermissions;
    internal byte MediaAutoplayEnabled;
    internal byte FileSystemAccessEnabled;
    internal byte WebSecurityEnabled;
    internal byte JavascriptClipboardAccessEnabled;
    internal byte MediaStreamEnabled;
    internal byte SmoothScrollingEnabled;
    internal byte IgnoreCertificateErrorsEnabled;
    internal byte StatusBarEnabled;
    internal byte BrowserShortcutsEnabled;
    internal byte NotificationsEnabled;

    // Background color (RGBA)
    internal byte BackgroundColorR;
    internal byte BackgroundColorG;
    internal byte BackgroundColorB;
    internal byte BackgroundColorA;

    // Menu
    internal IntPtr MenuBarJson;
    internal IntPtr WebMessageBytesReceivedHandler;

    // ABI version
    internal int Size;
}
