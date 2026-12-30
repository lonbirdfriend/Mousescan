using MouseScan.Core.Input;
using MouseScan.Core.Settings;
using MouseScan.Core.Setup;
using Xunit;

namespace MouseScan.Core.Tests;

public sealed class DeviceSwitchTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Box_that_reports_only_on_change_is_learned_after_press_and_release()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        Assert.Null(l.Feed("VID_1234&PID_0001", new byte[] { 0x00, 0x00 }, false, Ms(100)));
        Assert.Null(l.Feed("VID_1234&PID_0001", new byte[] { 0x04, 0x00 }, false, Ms(1000)));   // drücken
        var s = l.Feed("VID_1234&PID_0001", new byte[] { 0x00, 0x00 }, false, Ms(1250));      // loslassen
        Assert.NotNull(s);
        Assert.Equal(0, s!.ByteIndex);
        Assert.Equal(0x04, s.Mask);
        Assert.False(s.ActiveLow);
        Assert.Equal(2, s.ReportLength);
        Assert.Equal(-1, s.ReportId);
        Assert.True(s.Read("vid_1234&pid_0001", new byte[] { 0x04, 0x00 }));
        Assert.False(s.Read("VID_1234&PID_0001", new byte[] { 0x00, 0x00 }));
        Assert.Null(s.Read("VID_9999&PID_0001", new byte[] { 0x04, 0x00 }));
    }

    [Fact]
    public void When_the_first_report_is_already_the_press_a_second_press_learns_it_the_right_way_round()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        Assert.Null(l.Feed("box", new byte[] { 0x01 }, false, Ms(500)));    // erster Bericht = gedrückt
        Assert.Null(l.Feed("box", new byte[] { 0x00 }, false, Ms(700)));    // los – noch unklar
        Assert.Null(l.Feed("box", new byte[] { 0x01 }, false, Ms(1500)));   // zweiter Druck
        var s = l.Feed("box", new byte[] { 0x00 }, false, Ms(1700));
        Assert.NotNull(s);
        Assert.False(s!.ActiveLow);
        Assert.True(s.Read("box", new byte[] { 0x01 }));
    }

    [Fact]
    public void Numbered_reports_skip_the_report_id_and_must_match_it()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        l.Feed("pad", new byte[] { 0x02, 0x00, 0x00 }, true, Ms(10));
        l.Feed("pad", new byte[] { 0x02, 0x00, 0x10 }, true, Ms(400));
        var s = l.Feed("pad", new byte[] { 0x02, 0x00, 0x00 }, true, Ms(600));
        Assert.NotNull(s);
        Assert.Equal(2, s!.ReportId);
        Assert.Equal(2, s.ByteIndex);
        Assert.Null(s.Read("pad", new byte[] { 0x03, 0x00, 0x10 }));   // anderer Bericht
        Assert.True(s.Read("pad", new byte[] { 0x02, 0x00, 0x10 }));
        Assert.Equal("pad – Eingang 13", s.Describe());
    }

    [Fact]
    public void Jittering_axis_bits_are_ignored_and_the_real_button_wins()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        var t = 0.0;
        DeviceSignal? s = null;
        // Byte 0: Achse rauscht im untersten Bit, alle 8 ms ein Bericht. Byte 1: Taste.
        for (int i = 0; i < 200 && s == null; i++, t += 8)
        {
            byte axis = (byte)(0x80 | (i % 2));
            byte button = (byte)(t is >= 800 and < 1100 ? 0x01 : 0x00);
            s = l.Feed("joy", new[] { axis, button }, false, Ms(t));
        }
        Assert.NotNull(s);
        Assert.Equal(1, s!.ByteIndex);
        Assert.Equal(0x01, s.Mask);
    }

    [Fact]
    public void Too_short_flicker_is_not_a_press()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        l.Feed("box", new byte[] { 0x00 }, false, Ms(0));
        l.Feed("box", new byte[] { 0x01 }, false, Ms(100));
        Assert.Null(l.Feed("box", new byte[] { 0x00 }, false, Ms(105)));
    }

    [Fact]
    public void Continuously_reporting_device_that_rests_at_one_is_learned_as_active_low()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        DeviceSignal? s = null;
        for (double t = 0; t < 2000 && s == null; t += 10)
        {
            byte v = (byte)(t is >= 1000 and < 1300 ? 0x00 : 0x08);
            s = l.Feed("vendor", new[] { (byte)0x00, v }, false, Ms(t));
        }
        Assert.NotNull(s);
        Assert.True(s!.ActiveLow);
        Assert.True(s.Read("vendor", new byte[] { 0x00, 0x00 }));
        Assert.False(s.Read("vendor", new byte[] { 0x00, 0x08 }));
    }

    /// <summary>Echte Aufzeichnung einer DIPAX-Box (IO-Warrior24): in Ruhe fa ff, gedrückt fa df, meldet nur Änderungen.</summary>
    [Fact]
    public void Dipax_box_with_io_warrior_is_learned_the_right_way_round_from_its_rest_state()
    {
        const string box = "VID_07C0&PID_1501&MI_00";
        byte[] rest = { 0x00, 0xFA, 0xFF }, pressed = { 0x00, 0xFA, 0xDF };
        var l = new DeviceSignalLearner();
        for (int round = 0; round < 2; round++)   // Einrichtung: drücken und zum Bestätigen noch einmal
        {
            l.Reset(Ms(round * 5000));
            l.Seed(box, rest, true);
            Assert.Null(l.Feed(box, pressed, true, Ms(round * 5000 + 1885)));
            var s = l.Feed(box, rest, true, Ms(round * 5000 + 2085));
            Assert.NotNull(s);
            Assert.True(s!.ActiveLow);
            Assert.Equal(2, s.ByteIndex);
            Assert.Equal(0x20, s.Mask);
            Assert.True(s.Read(box, pressed));
            Assert.False(s.Read(box, rest));
        }
    }

    [Fact]
    public void Com_port_lines_work_like_a_one_byte_report()
    {
        var l = new DeviceSignalLearner();
        l.Reset(Ms(0));
        l.Feed("COM3", new byte[] { 0 }, false, Ms(0));
        l.Feed("COM3", new byte[] { DeviceSignal.LineCts }, false, Ms(300));
        var s = l.Feed("COM3", new byte[] { 0 }, false, Ms(500));
        Assert.NotNull(s);
        s!.DeviceName = "COM3";
        Assert.Equal("COM3 – Leitung CTS", s.Describe());
    }

    [Fact]
    public void Software_switch_only_counts_injected_input_and_carries_no_warning()
    {
        var sw = new SwitchSettings();
        var c = new SwitchCapture(SwitchSourceKind.MouseButton, (int)MouseButtonKind.Left, "Linke Maustaste (von Taster-Software)") { Injected = true };
        sw.Apply(c);
        Assert.True(sw.OnlyInjected);
        Assert.Equal(MouseButtonKind.Left, sw.MouseButton);
        Assert.Equal("", SwitchSettings.WarningFor(c));

        sw.Apply(new SwitchCapture(SwitchSourceKind.Keyboard, 0x20, "Leertaste"));
        Assert.False(sw.OnlyInjected);
        Assert.NotEqual("", SwitchSettings.WarningFor(new SwitchCapture(SwitchSourceKind.Keyboard, 0x20, "Leertaste")));
    }

    [Fact]
    public void Device_switch_survives_saving_and_loading()
    {
        var s = new AppSettings();
        s.Switch.Apply(new SwitchCapture(SwitchSourceKind.HidDevice, 0, "DIPAX – Eingang 1")
        {
            Device = new DeviceSignal { Device = "VID_1234&PID_0001", DeviceName = "DIPAX", ReportLength = 3, ReportId = 1, ByteIndex = 1, Mask = 1 },
        });
        var copy = s.Clone().Normalize();
        Assert.Equal(SwitchSourceKind.HidDevice, copy.Switch.Source);
        Assert.True(copy.Switch.Device.SameAs(s.Switch.Device));
        Assert.Equal(true, copy.Switch.Device.Read("VID_1234&PID_0001", new byte[] { 1, 1, 0 }));
    }

    [Fact]
    public void Setup_confirms_a_device_switch_only_when_the_same_bit_comes_again()
    {
        var a = new SwitchCapture(SwitchSourceKind.HidDevice, 0, "Box – Eingang 1") { Device = new DeviceSignal { Device = "box", ReportLength = 1, Mask = 1 } };
        var b = new SwitchCapture(SwitchSourceKind.HidDevice, 0, "Box – Eingang 2") { Device = new DeviceSignal { Device = "box", ReportLength = 1, Mask = 2 } };
        var a2 = a with { Device = a.Device!.Copy() };
        Assert.False(a.SameAs(b));
        Assert.True(a.SameAs(a2));
    }
}
