using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace LuaToolsGui.Services;

/// <summary>Reject invalid SLSsteam YAML before touching the user's configuration.</summary>
internal static class SlsYamlValidation
{
    internal static void Validate(string text)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            if (stream.Documents.Count != 1 ||
                stream.Documents[0].RootNode is not YamlMappingNode)
                throw new InvalidDataException("SLSsteam config.yaml must contain one YAML mapping.");
        }
        catch (YamlException ex)
        {
            // Never include YAML source snippets in errors: the file can contain
            // depot keys, tokens, and other account-specific values.
            throw new InvalidDataException(
                $"SLSsteam config.yaml contains invalid YAML near line {ex.Start.Line + 1}.",
                ex);
        }
    }
}
