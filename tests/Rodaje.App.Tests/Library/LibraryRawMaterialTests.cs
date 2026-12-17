using Rodaje.App.Views.Library;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Library;

public sealed class LibraryRawMaterialTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rodaje-material-" + Guid.NewGuid().ToString("N"));

    private static MediaRef Source(string id) => new()
    {
        Id = id, Path = $@"D:\rodaje\c100-{id}.mp4", Name = $"Origen {id}", Duration = Time.FromSeconds(18),
        HasVideo = true, HasAudio = true, FrameRate = Rational.Fps30,
    };

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Renombrar_el_medio_es_local_y_busca_tambien_por_origen_y_archivo()
    {
        var org = new LibraryOrganization();
        MediaRef source = Source("a");
        Assert.True(org.SetDisplayName(source, "  Entrevista\n al fotógrafo  "));
        Assert.Equal("Entrevista al fotógrafo", org.DisplayName(source));
        Assert.Equal("Origen a", source.Name);
        Assert.Equal(@"D:\rodaje\c100-a.mp4", source.Path);
        Assert.Equal(1, org.Revision);
        Assert.False(org.SetDisplayName(source, "Entrevista al fotógrafo"));
        Assert.Equal(1, org.Revision);
        foreach (string text in new[] { "ENTREVISTA fotografo", "Origen", "c100-a.mp4" })
        {
            Assert.Same(source, Assert.Single(LibraryFilter.Apply([source], org, new LibraryQuery(Text: text))));
        }

        Assert.True(org.SetDisplayName(source, source.Name));
        Assert.Equal(source.Name, org.DisplayName(source));
        Assert.False(org.SetDisplayName(source, null));
        Assert.Empty(LibraryFilter.Apply([source], org, new LibraryQuery(Text: "fotografo")));
    }

    [Fact]
    public void Nombre_solo_se_guarda_y_al_podar_no_queda_huerfano()
    {
        var store = new LibraryOrganizationStore(_directory);
        var org = new LibraryOrganization();
        MediaRef source = Source("a");
        org.SetDisplayName(source, new string('x', 120));
        store.Save("proyecto", org);
        LibraryOrganization saved = store.Load("proyecto");
        Assert.Equal(LibraryOrganization.MaxNameLength, saved.DisplayName(source).Length);
        saved.Prune([]);
        Assert.Equal(source.Name, saved.DisplayName(source));
        Assert.Equal(1, saved.Revision);
        Assert.True(store.Prepare("proyecto", saved)!.Empty);
    }

    [Fact]
    public void Orden_manual_de_un_nivel_persiste_al_renombrar_y_se_puede_restablecer()
    {
        var org = new LibraryOrganization();
        LibraryFolder first = org.CreateFolder(null, "Audio");
        LibraryFolder second = org.CreateFolder(null, "Cámara");
        LibraryFolder child = org.CreateFolder(second.Id, "Cámaras auxiliares");
        Assert.False(org.StepFolder(child.Id, -1));
        Assert.False(org.StepFolder(second.Id, 1));
        Assert.False(org.StepFolder(second.Id, int.MaxValue));
        Assert.False(org.StepFolder("ausente", -1));
        Assert.Equal(3, org.Revision);
        Assert.True(org.StepFolder(second.Id, -1));
        Assert.Equal(4, org.Revision);
        Assert.True(org.Rename(second.Id, "Video"));
        LibraryFolder added = org.CreateFolder(null, "Ambiente");
        var store = new LibraryOrganizationStore(_directory);
        store.Save("proyecto", org);
        LibraryOrganization saved = store.Load("proyecto");
        Assert.Equal([second.Id, first.Id, added.Id], saved.Children(null).Select(f => f.Id));
        Assert.Equal([second.Id, child.Id, first.Id, added.Id], saved.Tree().Select(t => t.Folder.Id));
        Assert.Equal(0, saved.FindFolder(child.Id)!.Order);
        Assert.True(saved.SortFoldersByName(null));
        Assert.False(saved.SortFoldersByName(null));
        Assert.Equal([added.Id, first.Id, second.Id], saved.Children(null).Select(f => f.Id));
    }

    [Fact]
    public void Mover_la_carpeta_conserva_subcarpetas_y_medios_y_excluye_destinos_ciclicos()
    {
        var org = new LibraryOrganization();
        LibraryFolder root = org.CreateFolder(null, "Día 1");
        LibraryFolder other = org.CreateFolder(null, "Día 2");
        LibraryFolder moving = org.CreateFolder(root.Id, "Exteriores");
        LibraryFolder inside = org.CreateFolder(moving.Id, "Parque");
        org.CreateFolder(inside.Id, "Flores");
        LibraryFolder sibling = org.CreateFolder(root.Id, "Bandas");
        org.MoveMedia(["a"], inside.Id);
        Assert.True(org.StepFolder(moving.Id, -1));
        Assert.Equal([sibling.Id, other.Id], org.MoveTargets(moving.Id).Select(t => t.Folder.Id));
        Assert.False(org.MoveFolder(moving.Id, inside.Id));
        Assert.True(org.MoveFolder(moving.Id, other.Id));
        Assert.Equal(0, moving.Order);
        Assert.Equal([other.Id, moving.Id, inside.Id], org.PathTo(org.FolderOf("a")).Select(f => f.Id));
        Assert.Empty(org.MoveTargets("ausente"));
    }

    [Fact]
    public void Subclip_renombrado_mantiene_limites_y_se_puede_encontrar_desde_fuera_de_la_carpeta()
    {
        var org = new LibraryOrganization();
        MediaRef source = Source("v");
        org.MoveMedia([source.Id], org.CreateFolder(null, "Viaje").Id);
        org.SetDisplayName(source, "Vuelo");
        Subclip clip = org.AddSubclip(source.Id, "Selección", Time.FromSeconds(1), Time.FromSeconds(3));
        Assert.True(org.RenameSubclip(clip.Id, "Despegue"));
        var store = new LibraryOrganizationStore(_directory);
        store.Save("proyecto", org);
        LibraryOrganization read = store.Load("proyecto");
        Assert.Equal(clip with { Name = "Despegue" }, read.FindSubclip(clip.Id));
        Assert.Equal("Vuelo", read.DisplayName(source));
        Assert.Empty(LibraryFilter.Apply([source], read, new LibraryQuery()));
        Assert.Single(LibraryFilter.Apply([source], read, new LibraryQuery(AllFolders: true)));
        Assert.Empty(LibraryFilter.Folders(read, new LibraryQuery(AllFolders: true)));
        Assert.Single(LibraryFilter.Apply([source], read, new LibraryQuery(Text: "despegue")));
        Assert.Empty(LibraryFilter.Apply([source], read, new LibraryQuery(Text: "seleccion")));
    }

    [Theory]
    [InlineData(false, true, null)]
    [InlineData(true, false, null)]
    [InlineData(true, true, MediaMark.Favorite)]
    [InlineData(false, true, MediaMark.Rejected)]
    public void Coleccion_guarda_las_reglas_activas_favoritos_y_rechazos(bool favorites, bool hideRejected, MediaMark? mark)
    {
        var org = new LibraryOrganization();
        MediaRef[] media = [Source("a"), Source("b"), Source("c"), Source("d")];
        org.SetFavorite("a", true);
        org.SetMark("b", MediaMark.Rejected);
        org.SetFavorite("d", true);
        org.SetTags("a", ["Mayo"]);
        org.SetTags("b", ["Mayo"]);
        org.SetTags("c", ["Mayo"]);
        SmartBin active = org.SaveCollection(new SmartBin("", "Mayo", [new SmartRule(SmartField.Tag, "Mayo")]));
        var query = new LibraryQuery(Text: "Origen", FavoritesOnly: favorites, Mark: mark, HideRejected: hideRejected, CollectionId: active.Id);
        SmartBin saved = org.SaveCollection(SmartBin.FromFilters("Segunda", query, org));
        org.SaveCollection(saved with { Name = "Lista de mayo" });
        org.RemoveCollection(active.Id);
        var store = new LibraryOrganizationStore(_directory);
        store.Save("proyecto", org);
        LibraryOrganization read = store.Load("proyecto");
        Assert.Equal("Lista de mayo", read.FindCollection(saved.Id)!.Name);
        IReadOnlyList<MediaRef> expected = LibraryFilter.Apply(media, org, query with { CollectionId = null, Tag = "Mayo" });
        Assert.NotEmpty(expected);
        Assert.Equal(expected, LibraryFilter.Apply(media, read, new LibraryQuery(CollectionId: saved.Id)));
    }

    [Fact]
    public void El_recuento_de_todas_las_carpetas_recorre_los_medios_una_vez_y_cuenta_solo_hijos_directos()
    {
        var org = new LibraryOrganization();
        LibraryFolder first = org.CreateFolder(null, "Cámara A");
        LibraryFolder second = org.CreateFolder(null, "Cámara B");
        LibraryFolder child = org.CreateFolder(first.Id, "Descartes");
        org.MoveMedia(["a", "b"], first.Id);
        org.MoveMedia(["c"], child.Id);
        int visits = 0;
        IEnumerable<MediaRef> Media()
        {
            visits++;
            yield return Source("a");
            yield return Source("b");
            yield return Source("c");
            yield return Source("d");
        }

        IReadOnlyDictionary<string, string> result = LibraryFilter.FolderSummaries(Media(), org, org.Children(null));
        Assert.Equal(1, visits);
        Assert.Equal("2 medios · 1 carpeta", result[first.Id]);
        Assert.Equal("Vacía", result[second.Id]);
        Assert.False(result.ContainsKey(child.Id));
        Assert.Empty(LibraryFilter.FolderSummaries(Media(), org, []));
        Assert.Equal(1, visits);
    }
}
