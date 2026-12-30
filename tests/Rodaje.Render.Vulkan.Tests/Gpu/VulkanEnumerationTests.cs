using Rodaje.Render.Gpu.Vulkan;
using TerraFX.Interop.Vulkan;

namespace Rodaje.Render.Tests.Gpu;

public sealed unsafe class VulkanEnumerationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Una_GPU_retirada_entre_las_dos_consultas_no_deja_handles_vacios(int remaining)
    {
        VulkanGpu.EnumerateForTests = (_, count, devices) =>
        {
            if (devices is null) *count = 2;
            else
            {
                *count = (uint)remaining;
                for (int i = 0; i < remaining; i++) *(nint*)(devices + i) = i + 1;
            }
            return VkResult.VK_SUCCESS;
        };
        try
        {
            VkPhysicalDevice[] devices = VulkanGpu.EnumerateDevices(default);
            Assert.Equal(remaining, devices.Length);
            Assert.All(devices, device => Assert.NotEqual(default, device));
        }
        finally
        {
            VulkanGpu.EnumerateForTests = null;
        }
    }
}
