using Rodaje.App.Services;
using Rodaje.App.Views.Library;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Library;

public class LibraryQualityOfLifeTests
{
    [Fact]
    public void MenuUsesTheSelectionOnlyWhenItContainsTheTarget()
    {
        Assert.Equal(["b", "a"], LibrarySelection.TargetIds(["b", "a", "b"], "a"));
        Assert.Equal(["c"], LibrarySelection.TargetIds(["b", "a"], "c"));
        Assert.Equal(["a"], LibrarySelection.TargetIds([], "a"));
    }

    [Fact]
    public void ImportedExistingMediaKeepsItsFolder()
    {
        var organization = new LibraryOrganization();
        LibraryFolder original = organization.CreateFolder(null, "Originales");
        LibraryFolder open = organization.CreateFolder(null, "B-roll");
        organization.MoveMedia(["old"], original.Id);
        var imported = new ImportResult(["old", "new", "new"], []);
        List<string> added = imported.NewMediaIds(new HashSet<string>(["old"], StringComparer.Ordinal));
        Assert.Equal(["new"], added);
        organization.MoveMedia(added, open.Id);
        Assert.Equal(original.Id, organization.FolderOf("old"));
        Assert.Equal(open.Id, organization.FolderOf("new"));
    }

    [Fact]
    public void FolderConfirmationCountsDescendantsButKeepsTheirFolders()
    {
        var organization = new LibraryOrganization();
        LibraryFolder folder = organization.CreateFolder(null, "Tomas");
        Assert.Null(LibraryFilter.DeleteFolderNotice([], organization, folder.Id));
        LibraryFolder child = organization.CreateFolder(folder.Id, "Día 1");
        Assert.NotNull(LibraryFilter.DeleteFolderNotice([], organization, folder.Id));
        organization.MoveMedia(["a"], folder.Id);
        organization.MoveMedia(["b"], child.Id);
        string notice = LibraryFilter.DeleteFolderNotice([new MediaRef { Id = "a" }, new MediaRef { Id = "b" }], organization, folder.Id)!;
        Assert.Contains("2 medios", notice, StringComparison.Ordinal);
        Assert.Contains("1 medio pasará directamente", notice, StringComparison.Ordinal);
        Assert.Contains("1 subcarpeta subirá", notice, StringComparison.Ordinal);
        Assert.Contains("No se puede deshacer", notice, StringComparison.Ordinal);
        organization.DeleteFolder(folder.Id);
        Assert.Null(organization.FolderOf("a"));
        Assert.Equal(child.Id, organization.FolderOf("b"));
        Assert.Null(organization.FindFolder(child.Id)!.ParentId);
    }
}
