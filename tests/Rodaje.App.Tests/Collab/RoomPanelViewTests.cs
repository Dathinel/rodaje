using Dathinel.Sala;
using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

/// <summary>El panel de la sala solo se repinta cuando cambia lo que enseña, y nunca con un menú «…» abierto.</summary>
public sealed class RoomPanelViewTests
{
    private static readonly RoomMember Ana = new("ana", "Ana", Rol.Editar, true, true, "uno-dos-tres-cuatro", 0);
    private static readonly RoomMember Luis = new("luis", "Luis", Rol.Editar, false, false, "a-b-c-d", 1);
    private static readonly RoomRequest Dani = new("dani", "Dani", "w-x-y-z");
    private static readonly RoomNotice Notice = new(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero), "Luis entró en la sala.", false);
    private static readonly RoomState Hosting = RoomState.Closed with { Phase = RoomPhase.Hosting, IsHost = true, MyKey = "ana", Members = [Ana, Luis] };

    private static string Signature(RoomState state, params RoomNotice[] notices) =>
        RoomPanelView.Signature(state, notices, [], false, "", Rol.Editar);

    [Fact]
    public void El_mismo_estado_da_la_misma_firma_aunque_sea_otra_instantanea()
    {
        RoomState again = Hosting with { Members = [Ana with { }, Luis with { }] };

        Assert.Equal(Signature(Hosting, Notice), Signature(again, Notice with { }));
    }

    [Fact]
    public void La_firma_cambia_con_un_miembro_una_solicitud_un_aviso_o_la_fase()
    {
        string before = Signature(Hosting, Notice);

        Assert.NotEqual(before, Signature(Hosting with { Members = [Ana, Luis with { Role = Rol.Mirar }] }, Notice));
        Assert.NotEqual(before, Signature(Hosting with { Members = [Ana, Luis with { Online = false }] }, Notice));
        Assert.NotEqual(before, Signature(Hosting with { Members = [Ana] }, Notice));
        Assert.NotEqual(before, Signature(Hosting with { Requests = [Dani] }, Notice));
        Assert.NotEqual(before, Signature(Hosting, Notice, Notice with { Text = "Un cambio no entró." }));
        Assert.NotEqual(before, Signature(Hosting));
        Assert.NotEqual(before, Signature(Hosting with { Phase = RoomPhase.Ended, Problem = "La sala terminó." }, Notice));
        Assert.NotEqual(before, Signature(Hosting with { StandbyKey = "luis" }, Notice));
        Assert.NotEqual(before, RoomPanelView.Signature(Hosting, [Notice], [], true, "", Rol.Editar));
        Assert.NotEqual(before, RoomPanelView.Signature(Hosting, [Notice], [], false, "", Rol.Mirar));
        Assert.NotEqual(before, RoomPanelView.Signature(Hosting, [Notice], [new UnsettledChange("p1", "Mover clip", "No entró", null!)], false, "", Rol.Editar));
    }

    [Fact]
    public void Lo_que_no_cambia_no_se_repinta()
    {
        RoomPanelRenderGate gate = new();

        Assert.True(gate.ShouldRender(Signature(Hosting)));
        Assert.False(gate.ShouldRender(Signature(Hosting)));
        Assert.True(gate.ShouldRender(Signature(Hosting, Notice)));
    }

    [Fact]
    public void Con_un_menu_abierto_el_panel_no_se_repinta_hasta_que_se_cierra()
    {
        RoomPanelRenderGate gate = new();
        Assert.True(gate.ShouldRender(Signature(Hosting)));

        gate.Hold();
        // Llega un aviso y una solicitud con el menú «…» de Luis abierto: nada se toca.
        Assert.False(gate.ShouldRender(Signature(Hosting, Notice)));
        Assert.False(gate.ShouldRender(Signature(Hosting with { Requests = [Dani] }, Notice)));

        Assert.True(gate.Release());
        Assert.True(gate.ShouldRender(Signature(Hosting with { Requests = [Dani] }, Notice)));
        Assert.False(gate.Release());
    }

    [Fact]
    public void Sin_nada_pendiente_cerrar_el_menu_no_repinta()
    {
        RoomPanelRenderGate gate = new();
        Assert.True(gate.ShouldRender(Signature(Hosting)));

        gate.Hold();

        Assert.False(gate.Release());
    }

    [Fact]
    public void Cerrar_el_panel_suelta_los_menus_que_quedaran_contados()
    {
        RoomPanelRenderGate gate = new();
        gate.Hold();
        gate.Hold();
        Assert.False(gate.ShouldRender(Signature(Hosting)));
        Assert.False(gate.Release());

        Assert.True(gate.Reset());
        Assert.True(gate.ShouldRender(Signature(Hosting)));
    }

    [Fact]
    public void Las_solicitudes_con_el_mismo_nombre_se_distinguen_incluso_antes_de_dejarlas_entrar()
    {
        RoomRequest another = new("otro", "dani", "sol-mar-rio-pan");
        RoomState waiting = Hosting with { Requests = [Dani, another] };
        Assert.Equal("Dani (w-x-y-z)", RoomPanelView.RequestName(Dani, waiting));
        Assert.Equal("dani (sol-mar-rio-pan)", RoomPanelView.RequestName(another, waiting));
        Assert.Equal("Dani", RoomPanelView.RequestName(Dani, Hosting with { Requests = [Dani] }));
        Assert.Equal("Dani (w-x-y-z)", RoomPanelView.RequestName(Dani,
            Hosting with { Members = [Ana, Luis with { Alias = "Dani" }], Requests = [Dani] }));
    }

    [Fact]
    public void Los_botones_de_cada_tarjeta_dicen_a_quien_se_refieren()
    {
        Assert.Equal("Dejar entrar a Dani para editar", RoomPanelView.ApproveEditName("Dani"));
        Assert.Equal("Dejar entrar a Dani solo para mirar", RoomPanelView.ApproveViewName("Dani"));
        Assert.Equal("Rechazar a Dani", RoomPanelView.RejectName("Dani"));
        Assert.Equal("Conservar como nuevo: Mover clip", RoomPanelView.KeepName("Mover clip"));
        Assert.Equal("Descartar: Mover clip", RoomPanelView.DiscardName("Mover clip"));
    }
}
