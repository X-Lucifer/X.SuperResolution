using System.Runtime.InteropServices;
using System.Text;

namespace X.SuperResolution.Services;

/// <summary>Lists physical devices in the Vulkan loader's order used by NCNN.</summary>
internal static unsafe partial class VulkanDevices
{
    internal static Dictionary<int, string> Enumerate()
    {
        var devices = new Dictionary<int, string>();
        try
        {
            var createInfo = new InstanceCreateInfo { Type = 1 }; // VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO
            if (vkCreateInstance(in createInfo, 0, out var instance) != 0)
            {
                return devices;
            }

            try
            {
                uint count = 0;
                if (vkEnumeratePhysicalDevices(instance, ref count, null) != 0 || count == 0)
                {
                    return devices;
                }

                var handles = new nint[count];
                fixed (nint* buffer = handles)
                {
                    var result = vkEnumeratePhysicalDevices(instance, ref count, buffer);
                    if (result is not (0 or 5))
                    {
                        return devices; // VK_SUCCESS or VK_INCOMPLETE (device hot-plug).
                    }
                }

                for (var index = 0; index < count; index++)
                {
                    vkGetPhysicalDeviceProperties(handles[index], out var properties);
                    var name = new ReadOnlySpan<byte>(properties.DeviceName, 256);
                    var end = name.IndexOf((byte)0);
                    devices.Add(index, Encoding.UTF8.GetString(end < 0 ? name : name[..end]));
                }
            }
            finally
            {
                vkDestroyInstance(instance, 0);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // A missing or incompatible Vulkan driver should leave the rest of the workbench usable.
        }

        return devices;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InstanceCreateInfo
    {
        public uint Type;
        public nint Next;
        public uint Flags;
        public nint ApplicationInfo;
        public uint LayerCount;
        public nint LayerNames;
        public uint ExtensionCount;
        public nint ExtensionNames;
    }

    // VkPhysicalDeviceProperties is 824 bytes on win-x64. Only its fixed UTF-8 name is required.
    [StructLayout(LayoutKind.Explicit, Size = 824)]
    private struct PhysicalDeviceProperties
    {
        [FieldOffset(20)]
        public fixed byte DeviceName[256];
    }

    [LibraryImport("vulkan-1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int vkCreateInstance(in InstanceCreateInfo createInfo, nint allocator, out nint instance);

    [LibraryImport("vulkan-1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int vkEnumeratePhysicalDevices(nint instance, ref uint count, nint* devices);

    [LibraryImport("vulkan-1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void vkGetPhysicalDeviceProperties(nint device, out PhysicalDeviceProperties properties);

    [LibraryImport("vulkan-1.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void vkDestroyInstance(nint instance, nint allocator);
}