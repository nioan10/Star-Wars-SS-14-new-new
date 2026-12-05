#nullable enable
using Content.IntegrationTests.Fixtures;

using ServerTTS = Content.Server.Corvax.TTS.TTSSystem;

namespace Content.Corvax.Tests.Syndicate.TTS;

[TestFixture]
public sealed class TtsSanitizeTest : GameTest
{
    [Test]
    public async Task ReplacesAbbreviations()
    {
        var server = Pair.Server;
        var tts = server.System<ServerTTS>();

        await server.WaitPost(() =>
        {
            Assert.That(TtsReflection.CallSanitize(tts, "нт"), Is.EqualTo("Эн Тэ"));
            Assert.That(TtsReflection.CallSanitize(tts, "гсб"), Is.EqualTo("Гэ Эс Бэ"));
            Assert.That(TtsReflection.CallSanitize(tts, "id"), Is.EqualTo("Ай Ди"));
        });
    }

    [Test]
    public async Task StripsInvalidCharacters()
    {
        var server = Pair.Server;
        var tts = server.System<ServerTTS>();

        await server.WaitPost(() =>
        {
            var result = TtsReflection.CallSanitize(tts, "Hello * World #");
            Assert.That(result, Does.Not.Contain("*"));
            Assert.That(result, Does.Not.Contain("#"));
        });
    }

    [Test]
    public async Task EmptyInputReturnsEmpty()
    {
        var server = Pair.Server;
        var tts = server.System<ServerTTS>();

        await server.WaitPost(() =>
        {
            Assert.That(TtsReflection.CallSanitize(tts, ""), Is.Empty);
            Assert.That(TtsReflection.CallSanitize(tts, "   "), Is.Empty);
        });
    }
}

[TestFixture]
public sealed class TtsPlainTextTest : GameTest
{
    [Test]
    public void RequestDisablesSsml()
    {
        var type = typeof(Content.Server.Corvax.TTS.TTSManager).GetNestedType(
            "GenerateVoiceRequest", System.Reflection.BindingFlags.NonPublic);
        Assert.That(type, Is.Not.Null);
        var request = System.Activator.CreateInstance(type!);
        var json = System.Text.Json.JsonSerializer.Serialize(request, type!);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.That(document.RootElement.GetProperty("ssml").GetBoolean(), Is.False);
    }

    [Test]
    public async Task PreservesPlainText()
    {
        var server = Pair.Server;
        var tts = server.System<ServerTTS>();

        await server.WaitPost(() =>
        {
            Assert.That(TtsReflection.CallToSsml(tts, "Hello world", 0), Is.EqualTo("Hello world"));
            Assert.That(TtsReflection.CallToSsml(tts, "Hello world", 1), Is.EqualTo("Hello world"));
        });
    }

    [Test]
    public async Task PreservesXmlCharactersInPlainText()
    {
        var server = Pair.Server;
        var tts = server.System<ServerTTS>();

        await server.WaitPost(() =>
        {
            Assert.That(TtsReflection.CallToSsml(tts, "<test> & \"q\"", 0), Is.EqualTo("<test> & \"q\""));
        });
    }
}
