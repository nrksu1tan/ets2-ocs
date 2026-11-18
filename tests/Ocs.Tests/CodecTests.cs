using Ocs.Sii;

namespace Ocs.Tests;

public class CodecTests
{
    [Theory]
    [InlineData("driver")]
    [InlineData("sheffield")]
    [InlineData("tree_et")]
    [InlineData("c0nalco_beer")]
    public void Token_roundtrip(string s)
    {
        var v = BsiiDocument.EncodeToken(s);
        var bytes = PayloadEditor.EncodeId(s);
        Assert.Equal(9, bytes.Length);
        Assert.Equal(v, BitConverter.ToUInt64(bytes, 1));
    }

    [Theory]
    [InlineData(0x26c_ba39_5e78UL, "_nameless.26c.ba39.5e78")]
    [InlineData(0x1_0000_0000_0001UL, "_nameless.1.0000.0000.0001")]
    [InlineData(0x5UL, "_nameless.5")]
    public void Nameless_format_and_parse(ulong value, string text)
    {
        Assert.Equal(text, BsiiDocument.FormatNameless(value));
        Assert.Equal(value, PayloadEditor.ParseNameless(text));
    }

    [Fact]
    public void Text_float_format_matches_game_conventions()
    {
        Assert.Equal("0", SiiWriters.F(0f));
        Assert.Equal("10000", SiiWriters.F(10000f));
        Assert.Equal("&3ea1489b", SiiWriters.F(BitConverter.Int32BitsToSingle(0x3ea1489b)));
        Assert.Equal("Trucker", SiiWriters.QuoteString("Trucker"));
        Assert.Equal("\"ACME LOGISTICS\"", SiiWriters.QuoteString("ACME LOGISTICS"));
        Assert.Equal("\"\\xd0\\x94\"", SiiWriters.QuoteString("Д"));
        Assert.Equal("\"\"", SiiWriters.QuoteString(""));
    }

    [SamplesFact]
    public void All_real_saves_parse_completely()
    {
        foreach (var path in Samples.AllGames())
        {
            var doc = BsiiDocument.Load(path);
            Assert.Equal(3u, doc.Version);
            Assert.Single(doc.OfType("economy"));
            Assert.True(doc.Units.Count > 1000, path);
        }
    }

    [SamplesFact]
    public void Unedited_payload_is_byte_identical()
    {
        var doc = BsiiDocument.Load(Samples.Game("autosave"));
        Assert.Equal(doc.Payload, new PayloadEditor(doc).Apply());
    }

    [SamplesFact]
    public void ScsC_wrap_then_unwrap_is_identity()
    {
        var doc = BsiiDocument.Load(Samples.Game("autosave"));
        var wrapped = SiiWriters.WrapScsC(doc.Payload);
        Assert.Equal(SiiSignature.Encrypted, ScsCrypto.Detect(wrapped));
        Assert.Equal(doc.Payload, ScsCrypto.Unwrap(wrapped));
    }

    [SamplesFact]
    public void Text_writer_uses_game_quaternion_syntax()
    {
        var text = SiiWriters.ToText(BsiiDocument.Load(Samples.Game("autosave")));
        Assert.Contains(" user_mirror_rot[0]: (1; 0, 0, 0)\n", text);
        Assert.DoesNotContain(" user_mirror_rot[0]: (1, 0, 0, 0)", text);
    }

    [SamplesFact]
    public void Text_writer_roundtrips_every_value_of_a_real_save()
    {
        var doc = BsiiDocument.Load(Samples.Game("autosave"));
        var text = SiiWriters.ToText(doc);
        SiiTextReader.AssertEquivalent(text, doc);
    }
}
