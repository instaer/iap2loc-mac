namespace Iap2Loc.Transport;

internal sealed record BluetoothDevice(
    string Address, string Name, bool Connected, bool Remembered, bool Paired,
    bool LikelyApple, bool Iap2, uint ClassOfDevice);

internal static class BluetoothDevices
{
    public static List<BluetoothDevice> GetDevices() =>
        OperatingSystem.IsMacOS() ? MacBtRfcommTransport.GetDevices() : new();

    public static byte[]? TryGetLocalAdapterAddress() =>
        OperatingSystem.IsMacOS() ? MacBtRfcommTransport.GetLocalAdapterAddress() : null;

    public static void List()
    {
        var local = TryGetLocalAdapterAddress();
        if (local is not null)
            Log.Info("本机蓝牙适配器地址 " + string.Join(':', local.Select(b => b.ToString("X2"))));
        foreach (var device in GetDevices())
            Log.Info($"{device.Address}  {device.Name,-32}  {(device.Connected ? "系统已连接" : "已配对，在线未验证")}  {(device.Iap2 ? "iAP2 缓存" : device.LikelyApple ? "手机候选" : "类型未知")}");
        Log.Info("列表来自系统配对记录，并非实时附近扫描；选择当前 iPhone 的蓝牙地址。");
    }
}
