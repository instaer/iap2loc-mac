namespace Iap2Loc.Transport;

/// <summary>Do not guess the manufacturer from a short, stale MAC OUI list.</summary>
internal static class BluetoothDeviceClassifier
{
    public static string Normalize(string address)
    {
        var hex = address.Replace(":", "").Replace("-", "");
        if (hex.Length != 12 || !hex.All(Uri.IsHexDigit))
            throw new ArgumentException($"Invalid Bluetooth address: {address}");
        hex = hex.ToUpperInvariant();
        return string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    // A phone class is a candidate, not proof of being an Apple device.
    public static bool IsPhoneCandidate(string name, uint classOfDevice, bool hasIap2)
        => hasIap2 || ((classOfDevice >> 8) & 0x1F) == 0x02 ||
           (name.Contains("phone", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("headphone", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("microphone", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("earphone", StringComparison.OrdinalIgnoreCase)) ||
           name.Contains("ipad", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("ipod", StringComparison.OrdinalIgnoreCase) ||
           name.Contains("手机", StringComparison.Ordinal) ||
           name.Contains("平板", StringComparison.Ordinal);
}
