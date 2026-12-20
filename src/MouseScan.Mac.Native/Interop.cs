using System.Runtime.InteropServices;

namespace MouseScan.Mac.Native;

// Schnittstellen zu den macOS-Frameworks. Nur Typen ohne Umwandlung (blittable), damit es ohne Marshalling-Kosten
// und ohne Xcode-Bindungen geht. Alle Funktionen sind seit macOS 10.15 vorhanden.

[StructLayout(LayoutKind.Sequential)]
public struct CGPoint
{
    public double X, Y;
    public CGPoint(double x, double y) { X = x; Y = y; }
}

[StructLayout(LayoutKind.Sequential)]
public struct CGSize
{
    public double W, H;
}

[StructLayout(LayoutKind.Sequential)]
public struct CGRect
{
    public CGPoint Origin;
    public CGSize Size;
}

[StructLayout(LayoutKind.Sequential)]
public struct CFRange
{
    public nint Location, Length;
    public CFRange(nint location, nint length) { Location = location; Length = length; }
}

/// <summary>CoreFoundation: Zeichenketten, Listen, Wörterbücher, Run-Loop.</summary>
internal static unsafe class CF
{
    private const string Lib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(Lib)] public static extern void CFRelease(IntPtr cf);
    [DllImport(Lib)] public static extern IntPtr CFRetain(IntPtr cf);
    [DllImport(Lib)] public static extern IntPtr CFStringCreateWithCharacters(IntPtr alloc, char* chars, nint length);
    [DllImport(Lib)] public static extern nint CFStringGetLength(IntPtr s);
    [DllImport(Lib)] public static extern void CFStringGetCharacters(IntPtr s, CFRange range, char* buffer);
    [DllImport(Lib)] public static extern nuint CFGetTypeID(IntPtr cf);
    [DllImport(Lib)] public static extern nuint CFStringGetTypeID();
    [DllImport(Lib)] public static extern nuint CFArrayGetTypeID();
    [DllImport(Lib)] public static extern nuint CFBooleanGetTypeID();
    [DllImport(Lib)] public static extern nuint CFNumberGetTypeID();
    [DllImport(Lib)] public static extern nuint CFDictionaryGetTypeID();
    [DllImport(Lib)] public static extern nint CFArrayGetCount(IntPtr array);
    [DllImport(Lib)] public static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);
    [DllImport(Lib)] public static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(Lib)] public static extern IntPtr CFDictionaryCreate(IntPtr alloc, IntPtr* keys, IntPtr* values, nint count, IntPtr keyCallBacks, IntPtr valueCallBacks);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CFBooleanGetValue(IntPtr b);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CFNumberGetValue(IntPtr number, nint type, void* value);
    [DllImport(Lib)] public static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr alloc, IntPtr port, nint order);
    [DllImport(Lib)] public static extern IntPtr CFRunLoopGetCurrent();
    [DllImport(Lib)] public static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);
    [DllImport(Lib)] public static extern void CFRunLoopRun();
    [DllImport(Lib)] public static extern void CFRunLoopStop(IntPtr runLoop);
    [DllImport(Lib)] public static extern IntPtr CFDataGetBytePtr(IntPtr data);

    private const nint NumberSInt64 = 4, NumberDouble = 13;

    private static IntPtr _lib;
    private static IntPtr Handle => _lib != IntPtr.Zero ? _lib : _lib = NativeLibrary.Load(Lib);

    /// <summary>Adresse eines exportierten Symbols (z. B. einer Struktur wie kCFTypeDictionaryKeyCallBacks).</summary>
    public static IntPtr Symbol(string name) => NativeLibrary.GetExport(Handle, name);

    /// <summary>Wert einer exportierten Zeiger-Konstante (z. B. kCFRunLoopCommonModes).</summary>
    public static IntPtr Constant(string name) => Marshal.ReadIntPtr(Symbol(name));

    public static IntPtr CommonModes => Constant("kCFRunLoopCommonModes");
    public static IntPtr True => Constant("kCFBooleanTrue");

    /// <summary>Neue CFString (+1) – mit <see cref="CFRelease"/> freigeben.</summary>
    public static IntPtr Str(string s)
    {
        fixed (char* p = s) return CFStringCreateWithCharacters(IntPtr.Zero, p, s.Length);
    }

    public static string? ToStr(IntPtr cf)
    {
        if (cf == IntPtr.Zero || CFGetTypeID(cf) != CFStringGetTypeID()) return null;
        nint n = CFStringGetLength(cf);
        if (n == 0) return "";
        var buf = new char[n];
        fixed (char* p = buf) CFStringGetCharacters(cf, new CFRange(0, n), p);
        return new string(buf);
    }

    public static bool? ToBool(IntPtr cf) =>
        cf != IntPtr.Zero && CFGetTypeID(cf) == CFBooleanGetTypeID() ? CFBooleanGetValue(cf) : null;

    public static double? ToDouble(IntPtr cf)
    {
        if (cf == IntPtr.Zero || CFGetTypeID(cf) != CFNumberGetTypeID()) return null;
        double d;
        return CFNumberGetValue(cf, NumberDouble, &d) ? d : null;
    }

    public static long? ToLong(IntPtr cf)
    {
        if (cf == IntPtr.Zero || CFGetTypeID(cf) != CFNumberGetTypeID()) return null;
        long l;
        return CFNumberGetValue(cf, NumberSInt64, &l) ? l : null;
    }

    public static bool IsArray(IntPtr cf) => cf != IntPtr.Zero && CFGetTypeID(cf) == CFArrayGetTypeID();

    /// <summary>Wert zu einem Schlüssel (Zeichenkette) – ohne Besitz, nicht freigeben.</summary>
    public static IntPtr Get(IntPtr dict, string key)
    {
        var k = Str(key);
        try { return CFDictionaryGetValue(dict, k); }
        finally { CFRelease(k); }
    }

    /// <summary>Wörterbuch mit einem Eintrag (Schlüssel und Wert werden vom Wörterbuch gehalten).</summary>
    public static IntPtr Dict(IntPtr key, IntPtr value) =>
        CFDictionaryCreate(IntPtr.Zero, &key, &value, 1, Symbol("kCFTypeDictionaryKeyCallBacks"), Symbol("kCFTypeDictionaryValueCallBacks"));
}

/// <summary>CoreGraphics: Ereignisse lesen, abfangen und erzeugen; Bildschirme und Fensterliste.</summary>
internal static unsafe class CG
{
    private const string Lib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    // Ereignisarten
    public const uint LeftDown = 1, LeftUp = 2, RightDown = 3, RightUp = 4, MouseMoved = 5, LeftDragged = 6,
        RightDragged = 7, KeyDown = 10, KeyUp = 11, FlagsChanged = 12, ScrollWheel = 22, OtherDown = 25, OtherUp = 26,
        OtherDragged = 27, TapDisabledByTimeout = 0xFFFFFFFE, TapDisabledByUserInput = 0xFFFFFFFF;

    // Felder
    public const uint FieldClickState = 1, FieldButtonNumber = 3, FieldAutorepeat = 8, FieldKeycode = 9, FieldUserData = 42,
        FieldSourceStateId = 45;
    /// <summary>kCGEventSourceStateHIDSystemState: Das Ereignis kommt von echter Hardware.</summary>
    public const long SourceHardware = 1;

    // Umschalttasten
    public const ulong FlagShift = 0x20000, FlagControl = 0x40000, FlagOption = 0x80000, FlagCommand = 0x100000;

    [DllImport(Lib)] public static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(Lib)] public static extern IntPtr CGEventCreateMouseEvent(IntPtr source, uint type, CGPoint position, uint button);
    [DllImport(Lib)] public static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort keycode, [MarshalAs(UnmanagedType.U1)] bool keyDown);
    [DllImport(Lib)] public static extern IntPtr CGEventCreateScrollWheelEvent2(IntPtr source, uint units, uint wheelCount, int wheel1, int wheel2, int wheel3);
    [DllImport(Lib)] public static extern void CGEventKeyboardSetUnicodeString(IntPtr ev, nuint length, char* text);
    [DllImport(Lib)] public static extern void CGEventSetFlags(IntPtr ev, ulong flags);
    [DllImport(Lib)] public static extern ulong CGEventGetFlags(IntPtr ev);
    [DllImport(Lib)] public static extern void CGEventSetIntegerValueField(IntPtr ev, uint field, long value);
    [DllImport(Lib)] public static extern long CGEventGetIntegerValueField(IntPtr ev, uint field);
    [DllImport(Lib)] public static extern CGPoint CGEventGetLocation(IntPtr ev);
    [DllImport(Lib)] public static extern void CGEventSetLocation(IntPtr ev, CGPoint p);
    [DllImport(Lib)] public static extern void CGEventPost(uint tap, IntPtr ev);

    [DllImport(Lib)]
    public static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong eventsOfInterest,
        delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);
    [DllImport(Lib)] public static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.U1)] bool enable);

    [DllImport(Lib)] public static extern uint CGMainDisplayID();
    [DllImport(Lib)] public static extern CGRect CGDisplayBounds(uint display);
    [DllImport(Lib)] public static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CGPreflightListenEventAccess();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CGRequestListenEventAccess();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CGPreflightPostEventAccess();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool CGRequestPostEventAccess();
}

/// <summary>Bedienungshilfen (HIServices): fokussiertes Element, Bedienflächen, Berechtigung.</summary>
internal static unsafe class AX
{
    private const string Lib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    public const int Success = 0;
    public const int ValueCGPoint = 1, ValueCGSize = 2;

    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AXIsProcessTrusted();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport(Lib)] public static extern IntPtr AXUIElementCreateSystemWide();
    [DllImport(Lib)] public static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(Lib)] public static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);
    [DllImport(Lib)] public static extern int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);
    [DllImport(Lib)] public static extern int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);
    [DllImport(Lib)] public static extern int AXUIElementGetPid(IntPtr element, out int pid);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AXValueGetValue(IntPtr value, int type, void* result);
}

/// <summary>Tastaturbelegung (Carbon): welche Taste welches Zeichen schreibt – für Kurzbefehle wie ⌘C.</summary>
internal static unsafe class TIS
{
    private const string Lib = "/System/Library/Frameworks/Carbon.framework/Frameworks/HIToolbox.framework/HIToolbox";
    private const string CoreServices = "/System/Library/Frameworks/CoreServices.framework/CoreServices";

    [DllImport(Lib)] public static extern IntPtr TISCopyCurrentKeyboardLayoutInputSource();
    [DllImport(Lib)] public static extern IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr key);
    [DllImport(Lib)] public static extern byte LMGetKbdType();

    [DllImport(CoreServices)]
    public static extern int UCKeyTranslate(IntPtr layout, ushort virtualKeyCode, ushort keyAction, uint modifierKeyState,
        uint keyboardType, uint keyTranslateOptions, uint* deadKeyState, nuint maxLength, nuint* actualLength, char* unicode);

    private static IntPtr _lib;
    public static IntPtr Constant(string name)
    {
        if (_lib == IntPtr.Zero) _lib = NativeLibrary.Load(Lib);
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(_lib, name));
    }
}

/// <summary>Objective-C-Laufzeit – für die wenigen AppKit-Aufrufe (Fensterebene, Programme, Medientasten).</summary>
internal static unsafe class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    [DllImport(Lib, EntryPoint = "objc_getClass")] private static extern IntPtr GetClass(byte* name);
    [DllImport(Lib, EntryPoint = "sel_registerName")] private static extern IntPtr GetSel(byte* name);

    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr SendN(IntPtr receiver, IntPtr selector, nint arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr SendU(IntPtr receiver, IntPtr selector, nuint arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern IntPtr SendB(IntPtr receiver, IntPtr selector, byte arg);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern nint SendRetN(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern int SendRetInt(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern byte SendRetB(IntPtr receiver, IntPtr selector);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] public static extern byte SendRetBU(IntPtr receiver, IntPtr selector, nuint arg);

    /// <summary>+[NSEvent otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:]</summary>
    [DllImport(Lib, EntryPoint = "objc_msgSend")]
    public static extern IntPtr SendOtherEvent(IntPtr receiver, IntPtr selector, nuint type, CGPoint location, nuint flags,
        double timestamp, nint windowNumber, IntPtr context, short subtype, nint data1, nint data2);

    private static readonly Dictionary<string, IntPtr> Classes = new(), Selectors = new();

    public static IntPtr Class(string name)
    {
        lock (Classes)
        {
            if (Classes.TryGetValue(name, out var c)) return c;
            var bytes = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* p = bytes) c = GetClass(p);
            return Classes[name] = c;
        }
    }

    public static IntPtr Sel(string name)
    {
        lock (Selectors)
        {
            if (Selectors.TryGetValue(name, out var s)) return s;
            var bytes = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* p = bytes) s = GetSel(p);
            return Selectors[name] = s;
        }
    }

    /// <summary>NSString → string (NSString ist mit CFString austauschbar).</summary>
    public static string? Str(IntPtr nsString) => CF.ToStr(nsString);

    /// <summary>string → NSString (autoreleased).</summary>
    public static IntPtr NSString(string s)
    {
        var cf = CF.Str(s);
        return Send(cf, Sel("autorelease"));
    }
}
