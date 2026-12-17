using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Xml;

namespace Rodaje.Core.Tests.Interchange;

public sealed class XmlLiteExchangeTests
{
    private static XmlNode Read(string xml) => XmlLite.Parse(xml, InterchangeLimits.Default);

    [Fact]
    public void Multiline_caption_and_marker_round_trip_in_text_and_attributes()
    {
        const string caption = "«Cámara & acción»\r\n\t<Élodie> \"6 > 5\" 🎬";
        var writer = new XmlLiteWriter("fcpxml");
        writer.Start("fcpxml").Start("marker").Attr("value", caption + "\u0002").Attr("note", null).End()
            .Element("text-style", caption + "\0").End();
        string document = writer.ToString();
        Assert.Contains("&#13;&#10;&#9;", document, StringComparison.Ordinal);
        XmlNode root = Read(document);
        XmlNode marker = Assert.Single(root.Elements("marker"));
        Assert.Equal(caption, marker["value"]);
        Assert.Null(marker["note"]);
        Assert.Equal(caption, root.Element("text-style")!.Text);
    }

    [Fact]
    public void Numeric_unicode_references_and_cdata_remain_local_to_each_caption()
    {
        XmlNode root = Read("\uFEFF" + """
            <?xml version='1.0'?>
            <!DOCTYPE text [<!ENTITY unused 'literal ] >'>]>
            <text>
              <text-style ref='s1'>&apos;A&apos; &amp; &#x1F3AC;<!-- corte -->&#10;<![CDATA[<B> & C]]></text-style>
              <?timeline review?>
              <text-style ref='s2'>&#128512; &lt; &quot;fin&quot; &gt;</text-style>
            </text>
            """);
        Assert.Equal(["'A' & 🎬\n<B> & C", "😀 < \"fin\" >"], root.Elements("text-style").Select(n => n.Text));
        Assert.Equal(["s1", "s2"], root.Children.Select(n => n["ref"]));
    }

    [Theory]
    [InlineData("<asset")]
    [InlineData("<asset id='a'name='B'/>")]
    [InlineData("<asset id 'a'/>")]
    [InlineData("<asset id=a/>")]
    [InlineData("<asset id='sin cierre/>")]
    [InlineData("<asset name='1 < 2'/>")]
    [InlineData("<asset id='a' id='b'/>")]
    [InlineData("<.asset/>")]
    [InlineData("<asset 3id='b'/>")]
    [InlineData("<asset name='A & B'/>")]
    [InlineData("<asset name='&;'/>")]
    [InlineData("<asset name='&unaEntidadDemasiadoLarga;'/>")]
    [InlineData("<asset name='&#xD800;'/>")]
    [InlineData("<asset name='&#1114112;'/>")]
    [InlineData("<asset name='&#xZZ;'/>")]
    [InlineData("<asset name='&#0;'/>")]
    [InlineData("<![CDATA[sin cierre")]
    [InlineData("<!-- sin cierre")]
    [InlineData("<?sin cierre")]
    public void Malformed_assets_point_to_the_original_line(string broken)
    {
        var error = Assert.Throws<InterchangeException>(() => Read("<fcpxml>\n<resources>\n" + broken));
        Assert.Contains("línea 3", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<![CDATA[texto]]><fcpxml/>")]
    [InlineData("<!DOCTYPE fcpxml [<!ENTITY x 'sin cierre'>")]
    [InlineData("<!DOCTYPE fcpxml [<!ENTITY x 'NO EXPANDIR'>]><fcpxml>&x;</fcpxml>")]
    public void An_invalid_prologue_or_custom_entity_is_never_interpreted(string xml) =>
        Assert.Throws<InterchangeException>(() => Read(xml));

    [Fact]
    public void Text_budget_counts_combined_decoded_fragments_and_attribute_values()
    {
        var limits = InterchangeLimits.Default with { MaxTextLength = 4 };
        const string caption = "A&#x1F3AC;<![CDATA[B]]>";
        Assert.Equal("A🎬B", XmlLite.Parse($"<t>{caption}</t>", limits).Text);
        Assert.Throws<InterchangeException>(() => XmlLite.Parse($"<t>{caption}&amp;</t>", limits));
        Assert.Throws<InterchangeException>(() => XmlLite.Parse($"<t>{caption}<![CDATA[C]]></t>", limits));
        Assert.Throws<InterchangeException>(() => XmlLite.Parse("<t name='AB&#x1F3AC;C'/>", limits));
    }

    [Fact]
    public void Tag_and_attribute_names_share_the_same_exact_size_limit()
    {
        string name = new('x', 256);
        Assert.Equal("abc", Read($"<{name} {name}='abc'/>")[name]);
        Assert.Throws<InterchangeException>(() => Read($"<{name}x/>"));
        Assert.Throws<InterchangeException>(() => Read($"<asset {name}x='abc'/>"));
    }

    [Fact]
    public void Late_attributes_and_unfinished_output_are_rejected_before_saving()
    {
        var writer = new XmlLiteWriter().Start("fcpxml").Element("note", "Pendiente");
        Assert.Throws<InvalidOperationException>(() => writer.Attr("version", "1.10"));
        Assert.Throws<InvalidOperationException>(() => writer.ToString());
        Assert.Equal("Pendiente", Read(writer.End().ToString()).Element("note")!.Text);
    }
}
