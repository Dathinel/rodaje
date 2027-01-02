using Rodaje.App.Services;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Settings;

// MediaRef.DefaultStillImageDuration es global: Normalize() lo toca, así que no corre a la vez que PreferencesViewModelTests.
[Collection("StillImageDefaults")]
public sealed class PersonalizationTests
{
    [Fact]
    public void Relieve_ActivadoDeFabricaConservaLaEleccionAlActualizarYReabrir()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(Path.Combine(dir.Path, SettingsStore.FileName));
        Assert.True(store.Current.ControlDepth);
        File.WriteAllText(store.Path, """{"uiScale":125}""");
        Assert.Null(store.Load());
        Assert.True(store.Current.ControlDepth);
        Assert.Equal(125, store.Current.UiScale);

        store.Current.ControlDepth = false;
        Assert.True(store.SaveIfChanged());
        Assert.Null(store.Load());
        Assert.False(store.Current.ControlDepth);
        Assert.False(store.Current.Clone().ControlDepth);
        Assert.False(store.SaveIfChanged());
    }

    [Fact]
    public void Relieve_ImportarYRestablecerSoloCambianLosAjustesAlGuardar()
    {
        using var dir = new TempDirectory();
        var registry = ShortcutCatalog.CreateRegistry();
        string path = Path.Combine(dir.Path, "plano" + PersonalProfile.Extension);
        PersonalProfile.Export(new AppSettings { ControlDepth = false }, registry, null, path);
        var live = new AppSettings();
        var import = new PersonalizationDraft(live, registry);
        Assert.Null(import.Import(path, null));
        Assert.False(import.Settings.ControlDepth);
        Assert.True(live.ControlDepth);
        import.Commit(live, registry);
        Assert.False(live.ControlDepth);

        Assert.True(PersonalProfile.Apply("""{"version":1}""", live, registry, null));
        Assert.False(live.ControlDepth);
        var reset = new PersonalizationDraft(live, registry);
        reset.ResetAll();
        Assert.True(reset.Settings.ControlDepth);
        Assert.False(live.ControlDepth);
        reset.Commit(live, registry);
        Assert.True(live.ControlDepth);
    }

    [Fact]
    public void ElBuscadorConservaLasFijadasEnAjustesYPerfilSinDuplicadasNiAccionesAjenas()
    {
        using var dir = new TempDirectory();
        var registry = ShortcutCatalog.CreateRegistry();
        var store = new SettingsStore(Path.Combine(dir.Path, SettingsStore.FileName));
        store.Current.PinnedActions = [ActionIds.Split, "no-existe", ActionIds.Export, ActionIds.Split, ShellShortcuts.FindAction];
        store.Save();
        Assert.Null(store.Load());
        Assert.Equal([ActionIds.Split, ActionIds.Export], store.Current.PinnedActions);
        var cloned = store.Current.Clone();
        cloned.PinnedActions.Clear();
        string profile = PersonalProfile.Serialize(store.Current, registry, null);
        var themes = new ThemeStore(dir.Path);
        Assert.True(PersonalProfile.Apply(profile, cloned, registry, themes));
        Assert.Equal(store.Current.PinnedActions, cloned.PinnedActions);
        Assert.True(PersonalProfile.Apply("""{"version":1}""", cloned, registry, themes));
        Assert.Equal(store.Current.PinnedActions, cloned.PinnedActions);
        Assert.True(PersonalProfile.Apply("""{"version":1,"pinnedActions":[null,"edit.undo","edit.undo","basura"]}""", cloned, registry, themes));
        Assert.Equal([ActionIds.Undo], cloned.PinnedActions);
        PersonalProfile.ResetAll(cloned, registry);
        Assert.Empty(cloned.PinnedActions);
    }

    [Fact]
    public void Contraste_WcagYAjusteDelAcento()
    {
        Assert.Equal(21, Personalization.Contrast(Personalization.White, 0xFF000000), 1);
        // El naranja grafito: 7:1 sobre el fondo oscuro, 2,4:1 sobre el panel claro.
        Assert.InRange(Personalization.Contrast(0xFFE8833A, 0xFF101010), 6.5, 7.5);
        Assert.InRange(Personalization.Contrast(0xFFE8833A, 0xFFE2E2E2), 1.9, 2.3);

        (uint fitted, bool adjusted) = Personalization.EnsureContrast(0xFFE8833A, 0xFFE2E2E2, Personalization.UiContrast);
        Assert.True(adjusted);
        Assert.True(Personalization.Contrast(fitted, 0xFFE2E2E2) >= Personalization.UiContrast);
        Assert.Equal((0xFFE8833Au, false), Personalization.EnsureContrast(0xFFE8833A, 0xFF101010, Personalization.UiContrast));
        Assert.Equal(Personalization.Ink, Personalization.ForegroundOn(0xFFE8833A));
        Assert.Equal(Personalization.White, Personalization.ForegroundOn(0xFF1D1D1D));
    }

    [Fact]
    public void Nombre_de_un_clip_se_lee_en_todos_los_temas()
    {
        foreach (ThemeDefinition theme in Themes.BuiltIn)
        {
            foreach (string clip in (string[])["VideoClipBrush", "AudioClipBrush", "TextClipBrush"])
            {
                uint body = theme.Color(clip);
                Assert.True(
                    Personalization.Contrast(Personalization.TextOn(body, theme.Color("TextBrush")), body) >= Personalization.TextContrast,
                    $"{theme.Name}: {clip}");
            }
        }

        Assert.Equal(0xFFECECECu, Personalization.TextOn(0xFF33587C, 0xFFECECEC));
    }

    /// <summary>El cuerpo de un clip con etiqueta es su color al 38 % sobre la pista; la zona apagada de un fundido, el panel al 70 % encima.</summary>
    [Fact]
    public void Nombre_de_un_clip_con_etiqueta_se_lee_tambien_bajo_un_fundido()
    {
        uint[] labels = [0xE5484D, 0xF76B15, 0xFFC53D, 0x46A758, 0x12A594, 0x3E63DD, 0x8E4EC6, 0xD6409F];
        foreach (ThemeDefinition theme in Themes.BuiltIn)
        {
            foreach (string track in (string[])["VideoTrackBrush", "AudioTrackBrush"])
            {
                foreach (uint label in labels)
                {
                    uint body = Over(label, 0x60, theme.Color(track));
                    uint faded = Over(theme.Color("PanelBrush"), 0xB3, body);
                    uint text = theme.Color("TextBrush");
                    Assert.True(Personalization.Contrast(text, body) >= Personalization.TextContrast, $"{theme.Name}: {label:X6} sobre {track}");
                    Assert.True(Personalization.Contrast(text, faded) >= Personalization.TextContrast, $"{theme.Name}: {label:X6} bajo un fundido en {track}");
                }
            }
        }

        static uint Over(uint top, uint alpha, uint bottom)
        {
            uint Channel(int shift) => (((((top >> shift) & 0xFF) * alpha) + (((bottom >> shift) & 0xFF) * (255 - alpha))) / 255) << shift;
            return 0xFF000000 | Channel(16) | Channel(8) | Channel(0);
        }
    }

    [Fact]
    public void Colores_SeLeenYEscribenEnHex()
    {
        Assert.True(Personalization.TryParseColor("#E8833A", out uint opaque));
        Assert.Equal(0xFFE8833Au, opaque);
        Assert.True(Personalization.TryParseColor("4de8833a", out uint translucent));
        Assert.Equal("#4DE8833A", Personalization.ToHex(translucent));
        Assert.Equal("#E8833A", Personalization.ToHex(opaque));
        Assert.False(Personalization.TryParseColor("#GGG", out _));
        Assert.False(Personalization.TryParseColor("", out _));
        Assert.True(Personalization.IsAchromatic(0xFF1D1D1D));
        Assert.False(Personalization.IsAchromatic(0xFFE8833A));
        Assert.Equal(0xB3EFEFEFu, Personalization.Invert(0xB3101010));
    }

    [Fact]
    public void Ajustes_AcotanEscalaFuenteTemaYFormato()
    {
        var s = new AppSettings
        {
            UiScale = 97, TimelineFontSize = (TimelineFontSize)9, Theme = "  ‮ ", AccentColor = "rojo",
            DefaultProjectAspect = "3:2", DefaultProjectShortSide = 999, DefaultProjectFrameRate = new Rational(7, 1), DefaultProjectFolder = "relativa\\carpeta",
        };
        s.Normalize();
        Assert.Equal(100, s.UiScale);
        Assert.Equal(TimelineFontSize.Normal, s.TimelineFontSize);
        Assert.Equal(Themes.GraphiteName, s.Theme);
        Assert.Null(s.AccentColor);
        Assert.Equal("16:9", s.DefaultProjectAspect);
        Assert.Equal(1080, s.DefaultProjectShortSide);
        Assert.Equal(Rational.Fps30, s.DefaultProjectFrameRate);
        Assert.Null(s.DefaultProjectFolder);
        Assert.Equal(new NewProjectFormat(1920, 1080, Rational.Fps30), s.NewProjectFormat);

        s.DefaultProjectAspect = "9:16";
        s.DefaultProjectShortSide = 720;
        s.DefaultProjectFrameRate = Rational.Fps25;
        s.AccentColor = "4f9dde";
        s.UiScale = 125;
        s.Normalize();
        Assert.Equal(new NewProjectFormat(720, 1280, Rational.Fps25), s.NewProjectFormat);
        Assert.Equal("#4F9DDE", s.AccentColor);
        Assert.Equal(125, s.UiScale);
    }

    [Fact]
    public void ProyectoNuevo_TomaElFormatoDeLosAjustes()
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), newProjectFormat: new NewProjectFormat(1080, 1080, Rational.Fps24));
        Assert.Equal((1080, 1080, Rational.Fps24), (session.Sequence.Width, session.Sequence.Height, session.Sequence.FrameRate));
    }

    [Fact]
    public void CarpetaDeProyectos_MandaSobreLaUltimaUsada()
    {
        using var dir = new TempDirectory();
        var s = new AppSettings { DefaultProjectFolder = dir.Path, LastProjectSaveFolder = Path.GetTempPath() };
        Assert.Equal(dir.Path, FileDialogFolderPolicy.SaveFolder(s, SaveDialogKind.Project));
        s.DefaultProjectFolder = Path.Combine(dir.Path, "no-existe");
        Assert.Equal(Path.GetTempPath(), FileDialogFolderPolicy.SaveFolder(s, SaveDialogKind.Project));
    }

    [Fact]
    public void Temas_DeSerieCumplenAAYElClaroInvierteLosGrises()
    {
        Assert.Empty(Themes.ContrastWarnings(Themes.Graphite));
        Assert.Empty(Themes.ContrastWarnings(Themes.HighContrast));
        Assert.True(Themes.IsLight(Themes.Light));
        Assert.False(Themes.IsLight(Themes.Graphite));
        Assert.Equal(0xFFEFEFEFu, Themes.Light.Color("BackgroundBrush"));
        Assert.Equal(Themes.Graphite.Color("VideoClipBrush"), Themes.Light.Color("VideoClipBrush"));
        Assert.True(Personalization.Contrast(Themes.Light.Color("AccentBrush"), Themes.Light.Color("PanelBrush")) >= Personalization.UiContrast);
        Assert.True(Personalization.Contrast(Themes.Light.Color("TextBrush"), Themes.Light.Color("PanelBrush")) >= Personalization.TextContrast);
        Assert.Equal(["Grafito", "Claro", "Alto contraste", "Crema", "Medianoche", "Terminal"], Themes.BuiltIn.Select(t => t.Name));
    }

    [Fact]
    public void GuardarUnTemaNoPisaNiSeCaeConUnArchivoIlegibleDelMismoNombre()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(new ThemeDefinition { Name = "Muestra" });
        string file = Assert.Single(Directory.GetFiles(dir.Path));
        byte[] broken = [0xC3, 0x28];
        File.WriteAllBytes(file, broken);

        var again = new ThemeStore(dir.Path);
        again.Load();
        again.Save(new ThemeDefinition { Name = "Muestra" });

        Assert.Equal(broken, File.ReadAllBytes(file));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }
    [Theory]
    [InlineData("Crema", true)]
    [InlineData("Medianoche", false)]
    [InlineData("Terminal", false)]
    public void Temas_LasBibliotecasDeEstiloSonDeSerieCompletasYAccesibles(string name, bool isLight)
    {
        ThemeDefinition theme = Assert.Single(Themes.BuiltIn, t => t.Name == name);
        Assert.Equal(Themes.Slots.Select(s => s.Key).Order(), theme.Colors.Keys.Order());
        Assert.All(theme.Colors.Values, color => Assert.True(Personalization.TryParseColor(color, out _)));
        Assert.Empty(Themes.ContrastWarnings(theme));
        Assert.Equal(isLight, Themes.IsLight(theme));
        Assert.True(Themes.IsBuiltIn(name.ToUpperInvariant()));
        Assert.Same(theme, Themes.Resolve(name.ToUpperInvariant(), [], windowsIsLight: !isLight, out string? warning));
        Assert.Null(warning);

        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        Assert.Throws<InvalidOperationException>(() => store.Save(theme));
        Assert.False(Themes.IsBuiltIn(store.FreeName(name)));
    }

    [Fact]
    public void Temas_ElTemaDeWinUISigueAlFondoYElTextoDelAcentoCumpleAA()
    {
        // ThemeResources.RequestedTheme es Light justo cuando IsLight: Claro y los propios de fondo claro.
        Assert.False(Themes.IsLight(Themes.HighContrast));
        ThemeDefinition own = Themes.Graphite.Copy("Papel");
        own.Set("BackgroundBrush", 0xFFF5F0E6);
        Assert.True(Themes.IsLight(own));
        own.Set("BackgroundBrush", 0xFF2A2420);
        Assert.False(Themes.IsLight(own));

        foreach (ThemeDefinition theme in Themes.BuiltIn)
        {
            foreach ((string name, uint accent) in Personalization.AccentPalette)
            {
                ThemeDefinition themed = Themes.WithAccent(theme, Themes.FitAccent(theme, accent).Accent);
                double contrast = Personalization.Contrast(themed.Color("AccentForegroundBrush"), themed.Color("AccentBrush"));
                Assert.True(contrast >= Personalization.TextContrast, $"{theme.Name}, {name}: {contrast:0.00}");
            }
        }
    }

    [Fact]
    public void Temas_UnTemaRotoAvisaYSeAplicaGrafito()
    {
        ThemeDefinition broken = Themes.Graphite.Copy("Mío");
        broken.Colors["TextBrush"] = "#1D1D1D";
        broken.Colors["AccentBrush"] = "no es un color";
        broken.Colors["Inventado"] = "#FFFFFF";
        ThemeDefinition normalized = Themes.Normalize(broken)!;
        Assert.Equal(Themes.Graphite.Color("AccentBrush"), normalized.Color("AccentBrush"));
        Assert.DoesNotContain("Inventado", normalized.Colors.Keys);
        Assert.Contains(Themes.ContrastWarnings(normalized), w => w.StartsWith("«Texto principal» sobre «Paneles»", StringComparison.Ordinal));

        Assert.Null(Themes.Parse("{ esto no es json"));
        Assert.Null(Themes.Parse("""{"version": 99, "name": "Futuro", "colors": {}}"""));
        Assert.Null(Themes.Parse("""{"version": 1, "name": "   ", "colors": {}}"""));
        Assert.Equal(Themes.Graphite, Themes.Resolve("Desconocido", [], windowsIsLight: false, out string? warning));
        Assert.Contains("Desconocido", warning);
        Assert.Equal(Themes.Light, Themes.Resolve(Personalization.FollowWindowsTheme, [], windowsIsLight: true, out warning));
        Assert.Null(warning);
    }

    [Fact]
    public void Temas_LaVersion1SubeALa2ConLasPistasDelColorDeLosPaneles()
    {
        Assert.Equal(2, Themes.CurrentVersion);
        Assert.Contains("VideoTrackBrush", Themes.Slots.Select(s => s.Key));
        Assert.Contains("AudioTrackBrush", Themes.Slots.Select(s => s.Key));
        Assert.Equal(Themes.Graphite.Color("PanelBrush"), Themes.Graphite.Color("VideoTrackBrush"));
        Assert.Equal(Themes.Light.Color("PanelBrush"), Themes.Light.Color("AudioTrackBrush"));

        // Un tema guardado por la 1.0.2: sin pistas, con los paneles azulados.
        ThemeDefinition v1 = Themes.Parse("""{"version": 1, "name": "Azul", "colors": {"PanelBrush": "#1A2A3A", "BackgroundBrush": "#0A1420"}}""")!;
        Assert.Equal(2, v1.Version);
        Assert.Equal(0xFF1A2A3Au, v1.Color("VideoTrackBrush"));
        Assert.Equal(0xFF1A2A3Au, v1.Color("AudioTrackBrush"));
        Assert.Equal(Themes.Graphite.Color("ControlBrush"), v1.Color("ControlBrush"));
        Assert.Contains("\"version\": 2", Themes.Serialize(v1), StringComparison.Ordinal);

        // Uno de la versión 2 al que le falte una pista la toma de Grafito, como cualquier otra clave; uno sin paneles tampoco falla.
        ThemeDefinition v2 = Themes.Parse("""{"version": 2, "name": "Azul", "colors": {"PanelBrush": "#1A2A3A", "VideoTrackBrush": "#223344"}}""")!;
        Assert.Equal(0xFF223344u, v2.Color("VideoTrackBrush"));
        Assert.Equal(Themes.Graphite.Color("AudioTrackBrush"), v2.Color("AudioTrackBrush"));
        ThemeDefinition bare = Themes.Parse("""{"version": 1, "name": "Vacío", "colors": {}}""")!;
        Assert.Equal(Themes.Graphite.Color("PanelBrush"), bare.Color("VideoTrackBrush"));
        Assert.Null(Themes.Parse("""{"version": 3, "name": "Futuro", "colors": {}}"""));

        // El perfil lleva el tema propio dentro, con su propia versión: también se migra.
        var registry = new ShortcutRegistry();
        registry.RegisterRange(EditorShortcuts.Catalog);
        var old = new ThemeDefinition { Version = 1, Name = "Azul", Colors = new Dictionary<string, string>(StringComparer.Ordinal) { ["PanelBrush"] = "#1A2A3A" } };
        string profile = PersonalProfile.Serialize(new AppSettings { Theme = "Azul" }, registry, old);
        // Dos «version»: la del perfil y la del tema, las dos en 1.
        Assert.Equal(3, profile.Split("\"version\": 1").Length);
        using var dir = new TempDirectory();
        var themes = new ThemeStore(dir.Path);
        Assert.True(PersonalProfile.Apply(profile, new AppSettings(), registry, themes));
        Assert.Equal(2, themes.Find("Azul")!.Version);
        Assert.Equal(0xFF1A2A3Au, themes.Find("Azul")!.Color("AudioTrackBrush"));

        // Las pistas entran en la comprobación AA: texto principal sobre ellas.
        ThemeDefinition dark = Themes.Graphite.Copy("Pistas claras");
        dark.Set("VideoTrackBrush", 0xFFDDDDDD);
        Assert.Contains(Themes.ContrastWarnings(dark), w => w.StartsWith("«Texto principal» sobre «Fondo de las pistas de video»", StringComparison.Ordinal));
    }

    [Fact]
    public void SeguirAWindows_SoloVuelveAAplicarSiCambiaElModo()
    {
        var follower = new WindowsThemeFollower();
        // Sin «Seguir a Windows», ningún aviso de Windows toca el tema.
        follower.Applied(Themes.GraphiteName, windowsIsLight: false);
        Assert.False(follower.ShouldReapply(Themes.GraphiteName, windowsIsLight: true));

        follower.Applied(Personalization.FollowWindowsTheme, windowsIsLight: false);
        Assert.False(follower.ShouldReapply(Personalization.FollowWindowsTheme, windowsIsLight: false));
        Assert.True(follower.ShouldReapply(Personalization.FollowWindowsTheme, windowsIsLight: true));
        follower.Applied(Personalization.FollowWindowsTheme, windowsIsLight: true);
        Assert.False(follower.ShouldReapply(Personalization.FollowWindowsTheme, windowsIsLight: true));
        Assert.True(follower.ShouldReapply(Personalization.FollowWindowsTheme, windowsIsLight: false));

        // Se eligió «Seguir a Windows» en Preferencias con la app ya aplicada en Grafito: el primer aviso aplica.
        follower.Applied(Themes.GraphiteName, windowsIsLight: true);
        Assert.True(follower.ShouldReapply(Personalization.FollowWindowsTheme, windowsIsLight: true));
    }

    [Fact]
    public void TemaConAcento_YNombresDeArchivoSeguros()
    {
        ThemeDefinition themed = Themes.WithAccent(Themes.Graphite, 0xFF4F9DDE);
        Assert.Equal(0xFF4F9DDEu, themed.Color("AccentBrush"));
        Assert.Equal(0x4D4F9DDEu, themed.Color("AccentSubtleBrush"));
        Assert.Equal(Personalization.Ink, themed.Color("AccentForegroundBrush"));

        Assert.Equal("CON_ mi_tema.rodaje-tema", Themes.FileName("CON: mi/tema"));
        Assert.Equal("_nul.rodaje-tema", Themes.FileName("nul"));
        Assert.Equal("Tema ñandú.rodaje-tema", Themes.FileName("Tema ñandú"));
        Assert.Null(Themes.CleanName(" ‏ "));
        Assert.Equal(40, Themes.CleanName(new string('a', 60))!.Length);
    }

    [Fact]
    public void AlmacenDeTemas_GuardaLeeYSaltaLosRotos()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        Assert.Empty(store.Load());
        ThemeDefinition own = Themes.Graphite.Copy("Mi tema");
        own.Set("AccentBrush", 0xFF2FB7A6);
        store.Save(own);
        File.WriteAllText(Path.Combine(dir.Path, "roto.rodaje-tema"), "{ roto");
        File.WriteAllText(Path.Combine(dir.Path, "serie.rodaje-tema"), Themes.Serialize(Themes.Graphite.Copy("Grafito")));
        Assert.Throws<InvalidOperationException>(() => store.Save(Themes.Light));

        var again = new ThemeStore(dir.Path);
        IReadOnlyList<string> warnings = again.Load();
        Assert.Equal(2, warnings.Count);
        Assert.Equal(["Mi tema"], again.Own.Select(t => t.Name));
        Assert.Equal(0xFF2FB7A6u, again.Find("mi tema")!.Color("AccentBrush"));
        Assert.Equal("Mi tema (copia)", again.FreeName("Mi tema"));
        Assert.Equal("Grafito (copia)", again.FreeName("Grafito"));
        Assert.True(again.Delete("Mi tema"));
        Assert.False(File.Exists(Path.Combine(dir.Path, "Mi tema.rodaje-tema")));
    }

    [Fact]
    public void Perfil_ExportaImportaYLimpiaLoQueVieneDeFuera()
    {
        var registry = new ShortcutRegistry();
        registry.RegisterRange(EditorShortcuts.Catalog);
        var settings = new AppSettings { Theme = "Mi tema", AccentColor = "#4F9DDE", UiScale = 110, TimelineFontSize = TimelineFontSize.Large, DefaultVideoTracks = 4, DefaultProjectAspect = "9:16", ShortcutPreset = ShortcutPreset.Agile };
        settings.Normalize();
        WorkspaceProfiles.SaveCurrent(settings, "Subtitulos", new WorkspaceProfile { LibraryWidth = 300 });
        ThemeDefinition own = Themes.Graphite.Copy("Mi tema");
        string json = PersonalProfile.Serialize(settings, registry, own);
        Assert.Contains("\"version\": 1", json);

        using var dir = new TempDirectory();
        var themes = new ThemeStore(dir.Path);
        var target = new AppSettings();
        Assert.True(PersonalProfile.Apply(json, target, registry, themes));
        Assert.Equal("Mi tema", target.Theme);
        Assert.NotNull(themes.Find("Mi tema"));
        Assert.False(File.Exists(Path.Combine(dir.Path, "Mi tema.rodaje-tema")));
        Assert.Equal("#4F9DDE", target.AccentColor);
        Assert.Equal(110, target.UiScale);
        Assert.Equal(TimelineFontSize.Large, target.TimelineFontSize);
        Assert.Equal(4, target.DefaultVideoTracks);
        Assert.Equal("9:16", target.DefaultProjectAspect);
        Assert.Equal(ShortcutPreset.Agile, target.ShortcutPreset);
        Assert.Equal(["Subtitulos"], target.Workspaces.Select(w => w.Name));
        Assert.Equal(300, target.LibraryWidth);

        string hostile = json.Replace("\"Subtitulos\"", "\"Sub\\u202Etitulos\"", StringComparison.Ordinal)
            .Replace("\"uiScale\": 110", "\"uiScale\": 7", StringComparison.Ordinal)
            .Replace("\"defaultProjectFolder\": null", "\"defaultProjectFolder\": \"..\\\\relativa\"", StringComparison.Ordinal);
        var cleaned = new AppSettings();
        Assert.True(PersonalProfile.Apply(hostile, cleaned, registry, null));
        Assert.Equal(["Subtitulos"], cleaned.Workspaces.Select(w => w.Name));
        Assert.Equal(100, cleaned.UiScale);
        Assert.Null(cleaned.DefaultProjectFolder);

        Assert.False(PersonalProfile.Apply("{ roto", new AppSettings(), registry, null));
        Assert.False(PersonalProfile.Apply("""{"version": 2}""", new AppSettings(), registry, null));
        Assert.Contains("No se pudo leer", new PersonalizationDraft(new AppSettings(), registry).Import(Path.Combine(dir.Path, "x.rodaje-perfil"), null) ?? "", StringComparison.Ordinal);

        PersonalProfile.ResetAll(target, registry);
        Assert.Equal(Themes.GraphiteName, target.Theme);
        Assert.Empty(target.Workspaces);
        Assert.Equal(ShortcutPreset.Rodaje, registry.Preset);
    }

    [Fact]
    public void Borrador_ImportarYRestablecerNoTocanLoVivoHastaGuardar()
    {
        var registry = new ShortcutRegistry();
        registry.RegisterRange(EditorShortcuts.Catalog);
        KeyChord x = KeyChord.Parse("X");
        registry.Rebind(ActionIds.Split, x);
        var live = new AppSettings { UiScale = 125, Theme = Themes.LightName };
        live.Normalize();
        WorkspaceProfiles.SaveCurrent(live, "Mío", new WorkspaceProfile { LibraryWidth = 300 });

        using var dir = new TempDirectory();
        var exported = new AppSettings { UiScale = 90, ShortcutPreset = ShortcutPreset.Classic };
        exported.Normalize();
        string path = Path.Combine(dir.Path, "p.rodaje-perfil");
        File.WriteAllText(path, PersonalProfile.Serialize(exported, new ShortcutRegistry(), null));

        var draft = new PersonalizationDraft(live, registry);
        Assert.Null(draft.Import(path, null));
        Assert.Equal(90, draft.Settings.UiScale);
        Assert.Equal(125, live.UiScale);
        draft.ResetAll();
        Assert.Empty(draft.Settings.Workspaces);
        Assert.Equal(ShortcutPreset.Rodaje, draft.Registry.Preset);
        Assert.False(draft.Registry.IsCustomized(ActionIds.Split));

        // Cancelar: lo vivo sigue igual.
        Assert.Equal(["Mío"], live.Workspaces.Select(w => w.Name));
        Assert.Equal(ActionIds.Split, registry.FindAction(x));
        Assert.Equal(Themes.LightName, live.Theme);

        // Guardar: se repiten los pasos en orden sobre lo vivo.
        Assert.True(draft.HasProfileChanges);
        draft.Commit(live, registry);
        Assert.False(draft.HasProfileChanges);
        Assert.Empty(live.Workspaces);
        Assert.Equal(Personalization.DefaultScale, live.UiScale);
        Assert.Null(registry.FindAction(x));
    }

    [Fact]
    public void Borrador_LosTemasBorradosYRenombradosSoloSeEscribenAlGuardar()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Mi claro"));
        store.Save(Themes.Graphite.Copy("Otro"));
        var registry = new ShortcutRegistry();
        var draft = new PersonalizationDraft(new AppSettings(), registry);

        draft.RenameTheme(store.Find("Mi claro")!, "Claro mío");
        draft.DeleteTheme(store, "Otro");
        Assert.Equal(["Claro mío"], store.Own.Select(t => t.Name));
        Assert.True(File.Exists(Path.Combine(dir.Path, "Mi claro.rodaje-tema")));
        Assert.True(File.Exists(Path.Combine(dir.Path, "Otro.rodaje-tema")));

        // Cancelar relee la carpeta: vuelve todo como estaba.
        Assert.Empty(store.Load());
        Assert.Equal(["Mi claro", "Otro"], store.Own.Select(t => t.Name));

        draft = new PersonalizationDraft(new AppSettings(), registry);
        draft.RenameTheme(store.Find("Mi claro")!, "Claro mío");
        draft.DeleteTheme(store, "Otro");
        draft.CommitThemes(store);
        Assert.Equal(["Claro mío.rodaje-tema"], Directory.GetFiles(dir.Path).Select(f => Path.GetFileName(f)));
        Assert.Empty(store.Load());
        Assert.Equal(Themes.Light.Color("BackgroundBrush"), store.Find("Claro mío")!.Color("BackgroundBrush"));
    }

    [Fact]
    public void Ajustes_LaCopiaEsIndependiente()
    {
        var live = new AppSettings { Theme = "Mío" };
        WorkspaceProfiles.SaveCurrent(live, "A", new WorkspaceProfile());
        AppSettings copy = live.Clone();
        copy.Theme = Themes.LightName;
        copy.Workspaces.Clear();
        Assert.Equal("Mío", live.Theme);
        Assert.Single(live.Workspaces);
    }

    [Fact]
    public void Borrador_RenombrarConFalloDeEscrituraConservaElTemaOriginal()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Original"));
        string original = File.ReadAllText(dir.File(Themes.FileName("Original")));
        var draft = new PersonalizationDraft(new AppSettings(), new ShortcutRegistry());
        draft.RenameTheme(store.Find("Original")!, "Nuevo");
        string blocked = dir.File(Themes.FileName("Nuevo") + ".tmp");
        Directory.CreateDirectory(blocked);

        Exception? error = Record.Exception(() => draft.CommitThemes(store));
        Assert.True(error is IOException or UnauthorizedAccessException, $"Se esperaba un fallo de escritura: {error}");

        Assert.True(File.Exists(dir.File(Themes.FileName("Original"))));
        Assert.Equal(original, File.ReadAllText(dir.File(Themes.FileName("Original"))));
        var reloaded = new ThemeStore(dir.Path);
        Assert.Empty(reloaded.Load());
        Assert.NotNull(reloaded.Find("Original"));
        Assert.Null(reloaded.Find("Nuevo"));
        Directory.Delete(blocked);
        draft.CommitThemes(store);
        Assert.False(File.Exists(dir.File(Themes.FileName("Original"))));
        Assert.Empty(reloaded.Load());
        Assert.NotNull(reloaded.Find("Nuevo"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Borrador_ConservaUnNombreDeTemaReutilizado(bool rename)
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Original"));
        var draft = new PersonalizationDraft(new AppSettings(), new ShortcutRegistry());
        if (rename)
        {
            ThemeDefinition theme = store.Find("Original")!;
            draft.RenameTheme(theme, "Nuevo");
            draft.RenameTheme(theme, "Original");
        }
        else
        {
            draft.DeleteTheme(store, "Original");
            store.Own.Add(Themes.Light.Copy("Original"));
        }

        draft.CommitThemes(store);

        Assert.Empty(store.Load());
        Assert.Equal("Original", Assert.Single(store.Own).Name);
        Assert.Equal(Themes.Light.Color("BackgroundBrush"), store.Own[0].Color("BackgroundBrush"));
    }

    [Fact]
    public void FormatoDePreferencias_ElPrimerVideoNoLoPisa() => UiThread.Run(async () =>
    {
        var prober = new FakeProber().Video("a.mp4", 10, 640, 360, new Rational(25, 1));
        var vertical = new EditorSession(new FakePlayback(), prober, new FakeDialogs { Choice = UnsavedChangesChoice.Discard }, new SequentialIdGenerator(), newProjectFormat: new NewProjectFormat(1080, 1920, Rational.Fps60));
        Assert.True(vertical.KeepsTemplateFormat);
        await vertical.ImportMediaAsync([Path.GetFullPath("a.mp4")]);
        Assert.Equal((1080, 1920, Rational.Fps60), (vertical.Sequence.Width, vertical.Sequence.Height, vertical.Sequence.FrameRate));

        Assert.True(await vertical.NewProjectAsync());
        Assert.True(vertical.KeepsTemplateFormat);

        // Con el de fábrica, el primer video sigue adaptando la secuencia, como antes.
        var factory = new EditorSession(new FakePlayback(), new FakeProber().Video("a.mp4", 10, 640, 360, new Rational(25, 1)), new FakeDialogs(), new SequentialIdGenerator(), newProjectFormat: NewProjectFormat.Factory);
        Assert.False(factory.KeepsTemplateFormat);
        await factory.ImportMediaAsync([Path.GetFullPath("a.mp4")]);
        Assert.Equal((640, 360), (factory.Sequence.Width, factory.Sequence.Height));
    });

    [Theory]
    [InlineData("Tema", "Tema.")]
    [InlineData("A/B", "A?B")]
    public void Temas_NombresConElMismoArchivoConservanAmbosTemas(string first, string second)
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy(first));
        string free = store.FreeName(second);
        Assert.NotEqual(Themes.FileName(first), Themes.FileName(free));
        store.Save(Themes.Graphite.Copy(free));
        Assert.Empty(store.Load());
        Assert.Equal(2, store.Own.Count);
        Assert.Equal(Themes.Light.Color("BackgroundBrush"), store.Find(first)!.Color("BackgroundBrush"));
    }

    [Fact]
    public void Temas_GuardarUnaColisionDirectaNoReemplazaOtroTema()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Tema"));
        store.Save(Themes.Graphite.Copy("Tema."));
        Assert.Empty(store.Load());
        Assert.Equal(2, store.Own.Count);
        Assert.Equal(Themes.Light.Color("BackgroundBrush"), store.Find("Tema")!.Color("BackgroundBrush"));
        store.Save(Themes.Terminal.Copy("Tema."));
        Assert.Empty(store.Load());
        Assert.Equal(Themes.Terminal.Color("BackgroundBrush"), store.Find("Tema.")!.Color("BackgroundBrush"));
        Assert.True(store.Delete("Tema."));
        Assert.Empty(store.Load());
        Assert.Equal("Tema", Assert.Single(store.Own).Name);
    }

    [Fact]
    public void Temas_EditarYBorrarUnArchivoConOtroNombreUsaElArchivoLeido()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("a.rodaje-tema"), Themes.Serialize(Themes.Light.Copy("Mío")));
        var store = new ThemeStore(dir.Path);
        Assert.Empty(store.Load());
        ThemeDefinition edited = store.Find("Mío")!;
        edited.Set("BackgroundBrush", Themes.Terminal.Color("BackgroundBrush"));
        store.Save(edited);
        Assert.Empty(store.Load());
        Assert.Equal(Themes.Terminal.Color("BackgroundBrush"), store.Find("Mío")!.Color("BackgroundBrush"));
        Assert.Single(Directory.GetFiles(dir.Path));
        Assert.True(store.Delete("Mío"));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Borrador_RenombrarConElMismoArchivoConservaSoloElNombreNuevo()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Tema"));
        var draft = new PersonalizationDraft(new AppSettings(), new ShortcutRegistry());
        draft.RenameTheme(store.Find("Tema")!, "Tema.");
        draft.CommitThemes(store);
        Assert.Empty(store.Load());
        Assert.Equal("Tema.", Assert.Single(store.Own).Name);
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Borrador_RenombrarVariasVecesNoBorraOtroTemaConElMismoArchivo()
    {
        using var dir = new TempDirectory();
        var store = new ThemeStore(dir.Path);
        store.Save(Themes.Light.Copy("Tema"));
        ThemeDefinition copy = Themes.Graphite.Copy("Nuevo");
        store.Own.Add(copy);
        var draft = new PersonalizationDraft(new AppSettings(), new ShortcutRegistry());
        draft.RenameTheme(copy, "Tema.");
        draft.RenameTheme(copy, "Tema..");
        draft.CommitThemes(store);
        Assert.Empty(store.Load());
        Assert.Equal(2, store.Own.Count);
        Assert.Equal(Themes.Light.Color("BackgroundBrush"), store.Find("Tema")!.Color("BackgroundBrush"));
        Assert.NotNull(store.Find("Tema.."));
    }

    [Fact]
    public void Un_perfil_con_espacio_nulo_no_modifica_ajustes_ni_temas()
    {
        using var dir = new TempDirectory();
        var themes = new ThemeStore(dir.Path);
        var settings = new AppSettings();
        string theme = settings.Theme;
        int scale = settings.UiScale;
        Assert.False(PersonalProfile.Apply("""{"version":1,"theme":"Claro","uiScale":125,"activeTheme":{"name":"Malo","colors":{}},"workspaces":[null]}""",
            settings, ShortcutCatalog.CreateRegistry(), themes));
        Assert.Equal(theme, settings.Theme);
        Assert.Equal(scale, settings.UiScale);
        Assert.Empty(themes.Own);
    }
}
