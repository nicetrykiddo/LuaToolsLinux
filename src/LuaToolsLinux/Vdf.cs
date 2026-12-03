namespace LuaToolsLinux;

// Text KeyValues parser. Preserves duplicate keys and nested objects, and never executes input.
internal sealed class Vdf
{
    public string? Value { get; }
    public List<KeyValuePair<string, Vdf>> Entries { get; } = new();
    public Vdf(string? value = null) => Value = value;
    public Vdf? Get(string key) => Entries.FirstOrDefault(p =>
        string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
    public string? Text(string key) => Get(key)?.Value;

    public static Vdf Parse(string input) => new Reader(input).ReadObject(false, 0);

    private sealed class Reader(string input)
    {
        private int pos;
        private void Skip()
        {
            while (pos < input.Length)
            {
                if (char.IsWhiteSpace(input[pos]) || input[pos] == '\uFEFF') { pos++; continue; }
                if (pos + 1 < input.Length && input[pos] == '/' && input[pos + 1] == '/')
                {
                    while (pos < input.Length && input[pos] != '\n') pos++;
                    continue;
                }
                break;
            }
        }

        private string ReadToken()
        {
            Skip();
            if (pos >= input.Length || input[pos] is '{' or '}')
                throw new FormatException($"Expected KeyValues token at offset {pos}.");
            if (input[pos] != '"')
            {
                int start = pos;
                while (pos < input.Length && !char.IsWhiteSpace(input[pos]) && input[pos] is not ('{' or '}')) pos++;
                return input[start..pos];
            }
            pos++;
            var result = new System.Text.StringBuilder();
            while (pos < input.Length)
            {
                char c = input[pos++];
                if (c == '"') return result.ToString();
                if (c == '\\' && pos < input.Length && input[pos] is '\\' or '"')
                    c = input[pos++];
                result.Append(c);
            }
            throw new FormatException("Unterminated quoted KeyValues token.");
        }

        public Vdf ReadObject(bool nested, int depth)
        {
            if (depth > 64) throw new FormatException("KeyValues nesting exceeds 64 levels.");
            var node = new Vdf();
            while (true)
            {
                Skip();
                if (pos == input.Length)
                {
                    if (nested) throw new FormatException("Missing closing KeyValues brace.");
                    return node;
                }
                if (input[pos] == '}')
                {
                    if (!nested) throw new FormatException("Unexpected closing KeyValues brace.");
                    pos++;
                    return node;
                }
                string key = ReadToken();
                Skip();
                Vdf value;
                if (pos < input.Length && input[pos] == '{')
                {
                    pos++;
                    value = ReadObject(true, depth + 1);
                }
                else value = new Vdf(ReadToken());
                node.Entries.Add(new(key, value));
            }
        }
    }
}
