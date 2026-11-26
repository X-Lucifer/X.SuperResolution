using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace X.SuperResolution.Services;

/// <summary>Static device information displayed on the activity and settings pages.</summary>
public sealed partial class HardwareSnapshot
{
    public string Manufacturer { get; private set; } = "—";
    public string ProductName { get; private set; } = "—";
    public string SerialNumber { get; private set; } = "—";
    public string Processor { get; private set; } = "—";
    public string MemorySize { get; private set; } = "—";
    public int CpuCore => Environment.ProcessorCount;
    public string UserName => Environment.UserName;
    public IReadOnlyDictionary<int, string> Gpus { get; private set; } = new Dictionary<int, string>();

    internal static HardwareSnapshot Read()
    {
        var snapshot = new HardwareSnapshot();
        if (!OperatingSystem.IsWindows())
        {
            return snapshot;
        }

        snapshot.ReadFirmware();
        if (GetPhysicallyInstalledSystemMemory(out var kilobytes) != 0)
        {
            snapshot.MemorySize = $"{kilobytes / 1048576m:F0} GB";
        }

        snapshot.Gpus = VulkanDevices.Enumerate();
        return snapshot;
    }

    private unsafe void ReadFirmware()
    {
        const uint rawSmbiosProvider = 0x52534D42; // 'RSMB'
        var size = GetSystemFirmwareTable(rawSmbiosProvider, 0, null, 0);
        if (size < 8 || size > Array.MaxLength)
        {
            return;
        }

        var buffer = new byte[size];
        uint bytesRead;
        fixed (byte* data = buffer)
        {
            bytesRead = GetSystemFirmwareTable(rawSmbiosProvider, 0, data, size);
        }

        if (bytesRead < 8 || bytesRead > size)
        {
            return;
        }

        var tableLength = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(4));
        if (tableLength > bytesRead - 8)
        {
            return;
        }

        ReadOnlySpan<byte> table = buffer.AsSpan(8, (int)tableLength);
        while (table.Length >= 4 && table[0] != 127)
        {
            // Each SMBIOS structure has a length-prefixed header and a double-NUL-terminated string table.
            var length = table[1];
            if (length < 4 || length > table.Length)
            {
                break;
            }

            var strings = table[length..];
            var end = strings.IndexOf("\0\0"u8);
            if (end < 0)
            {
                break;
            }

            strings = strings[..(end + 1)];

            if (table[0] == 1 && length >= 8)
            {
                Manufacturer = ReadString(strings, table[4]);
                ProductName = ReadString(strings, table[5]);
                SerialNumber = ReadString(strings, table[7]);
            }
            else if (table[0] == 4 && length > 0x10 && Processor == "—")
            {
                Processor = ReadString(strings, table[0x10]);
            }

            table = table[(length + end + 2)..];
        }
    }

    private static string ReadString(ReadOnlySpan<byte> strings, int index)
    {
        while (index > 0 && !strings.IsEmpty)
        {
            var end = strings.IndexOf((byte)0);
            if (end <= 0)
            {
                break;
            }

            if (--index == 0)
            {
                return Encoding.UTF8.GetString(strings[..end]).Trim();
            }

            strings = strings[(end + 1)..];
        }

        return "—";
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial uint GetSystemFirmwareTable(uint provider, uint tableId, byte* buffer, uint size);

    [LibraryImport("kernel32.dll")]
    private static partial int GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);
}