using Rodaje.Render.Gpu.Vulkan;

namespace Rodaje.Render.Tests;

public sealed class ValidationReportTests
{
    [Fact]
    public void An_unwritable_validation_report_does_not_escape_to_the_native_caller()
    {
        string folder = Directory.CreateTempSubdirectory("rodaje-validation-").FullName;
        try
        {
            string missing = Path.Combine(folder, "inexistente", "informe.txt");
            Assert.Null(Record.Exception(() => VulkanGpu.AppendValidationReport(missing, "error")));
            Assert.Null(Record.Exception(() => VulkanGpu.AppendValidationReport(folder, "error")));
            string file = Path.Combine(folder, "informe.txt");
            VulkanGpu.AppendValidationReport(file, "primer error");
            VulkanGpu.AppendValidationReport(file, "segundo error");
            Assert.Equal("primer error" + Environment.NewLine + "segundo error" + Environment.NewLine, File.ReadAllText(file));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
