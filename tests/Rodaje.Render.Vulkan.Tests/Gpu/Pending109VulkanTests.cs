using Rodaje.Render.Gpu;
using Rodaje.Render.Gpu.Vulkan;

namespace Rodaje.Render.Tests.Gpu;

public sealed class Pending109VulkanTests
{
    [VulkanTheory]
    [InlineData("vkEndCommandBuffer")]
    [InlineData("vkResetFences")]
    [InlineData("vkQueueSubmit")]
    public void Un_envio_rechazado_devuelve_su_contexto_y_no_bloquea_la_lectura_siguiente(string operation)
    {
        using VulkanGpu gpu = VulkanGpu.Create(preferSoftware: true);
        using GpuTexture texture = gpu.CreateTexture(new GpuTextureDesc(8, 8, GpuFormat.Rgba8Unorm, GpuTextureUsage.Sampled | GpuTextureUsage.RenderTarget));
        IGpuFrame failed = gpu.BeginFrame();
        failed.Clear(texture, new GpuColor(1, 0, 0, 1));
        FrameContext context = ((VulkanFrame)failed).Context;
        VulkanGpu.FailForTests = operation;
        try
        {
            Assert.Throws<RenderException>(failed.Dispose);
        }
        finally
        {
            VulkanGpu.FailForTests = null;
        }
        Assert.Equal(TerraFX.Interop.Vulkan.VkImageLayout.VK_IMAGE_LAYOUT_UNDEFINED, ((VulkanTexture)texture).Layout);
        using GpuReadback read = gpu.CreateReadback(8, 8, GpuFormat.Rgba8Unorm);
        using (IGpuFrame next = gpu.BeginFrame())
        {
            Assert.Same(context, ((VulkanFrame)next).Context);
            next.Clear(texture, new GpuColor(0.25f, 0, 0, 1));
            next.Copy(texture, new GpuBox(0, 0, 8, 8), read);
        }
        using GpuMappedRows rows = read.Map();
        Assert.InRange(rows.Row(0)[0], (byte)63, (byte)64);
    }
}
