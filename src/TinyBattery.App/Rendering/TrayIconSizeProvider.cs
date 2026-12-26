namespace TinyBattery.App.Rendering;

public interface ITrayIconSizeProvider
{
    int GetSize();
}

public sealed class TrayIconSizeProvider : ITrayIconSizeProvider
{
    // LofreeLocker draws a 32x32 HICON and lets Windows scale it for the tray.
    public int GetSize() => 32;
}
