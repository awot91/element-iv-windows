using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ElementIV.Serial;

/// <summary>
/// Cuts a stream of characters into complete JSON objects, whether or not the amp ends its
/// replies with a newline. Copes with braces inside strings and with objects that arrive in pieces.
/// </summary>
public sealed class JsonFramer(Action<JsonObject> onObject, Action<string, string> onError)
{
    private readonly StringBuilder _text = new();
    private int _depth;
    private bool _inString, _escaped;

    public void Reset()
    {
        _text.Clear();
        _depth = 0;
        _inString = _escaped = false;
    }

    public void Push(string text)
    {
        foreach (var ch in text)
        {
            if (ch == '\0')
            {
                // The firmware ends every reply with a NUL, and JSON text cannot contain one. Inside
                // an object it means the reply was cut short: drop it, or every later reply would be
                // swallowed as its continuation.
                if (_depth > 0)
                {
                    var cut = _text.ToString();
                    Reset();
                    onError("the reply was cut short", cut);
                }
                continue;
            }
            if (_depth == 0)
            {
                if (ch != '{') continue; // whatever is between objects: newlines, noise
                _text.Clear();
            }
            _text.Append(ch);
            if (_inString)
            {
                if (_escaped) _escaped = false;
                else if (ch == '\\') _escaped = true;
                else if (ch == '"') _inString = false;
                continue;
            }
            if (ch == '"') _inString = true;
            else if (ch == '{') _depth++;
            else if (ch == '}' && --_depth == 0)
            {
                var whole = _text.ToString();
                _text.Clear();
                JsonObject? parsed = null;
                try { parsed = JsonNode.Parse(whole) as JsonObject; }
                catch (JsonException) { }
                if (parsed is null) onError("the reply is not JSON", whole);
                else onObject(parsed);
            }
            if (_text.Length > 1_000_000) Reset(); // something that never ends
        }
    }
}
