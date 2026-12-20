using System;
using System.Globalization;
using System.Text;

namespace DashboardWeb;

/// <summary>
/// Minimal streaming JSON writer. Only what the snapshot needs: objects, arrays, strings,
/// finite numbers, booleans and null. Non-finite numbers are written as null.
/// </summary>
internal sealed class Json
{
    private readonly StringBuilder _sb;
    private bool _first = true;

    public Json(int capacity = 8192) => _sb = new StringBuilder(capacity);

    public override string ToString() => _sb.ToString();

    private void NewItem()
    {
        if (_first) _first = false;
        else _sb.Append(',');
    }

    public Json BeginObject()
    {
        NewItem();
        _sb.Append('{');
        _first = true;
        return this;
    }

    public Json EndObject()
    {
        _sb.Append('}');
        _first = false;
        return this;
    }

    public Json BeginArray()
    {
        NewItem();
        _sb.Append('[');
        _first = true;
        return this;
    }

    public Json EndArray()
    {
        _sb.Append(']');
        _first = false;
        return this;
    }

    /// <summary>Starts a property value; caller then writes exactly one value.</summary>
    public Json Key(string name)
    {
        NewItem();
        WriteString(name);
        _sb.Append(':');
        _first = true;
        return this;
    }

    public Json Value(string? value)
    {
        NewItem();
        if (value == null) _sb.Append("null");
        else WriteString(value);
        _first = false;
        return this;
    }

    public Json Value(long value)
    {
        NewItem();
        _sb.Append(value.ToString(CultureInfo.InvariantCulture));
        _first = false;
        return this;
    }

    public Json Value(double value)
    {
        NewItem();
        if (double.IsNaN(value) || double.IsInfinity(value)) _sb.Append("null");
        else _sb.Append(value.ToString("R", CultureInfo.InvariantCulture));
        _first = false;
        return this;
    }

    public Json Value(float value) => Value((double)value);

    public Json Value(bool value)
    {
        NewItem();
        _sb.Append(value ? "true" : "false");
        _first = false;
        return this;
    }

    public Json Null()
    {
        NewItem();
        _sb.Append("null");
        _first = false;
        return this;
    }

    /// <summary>Writes a pre-serialized JSON fragment as-is.</summary>
    public Json Raw(string json)
    {
        NewItem();
        _sb.Append(json);
        _first = false;
        return this;
    }

    public Json Prop(string name, string? value) => Key(name).Value(value);
    public Json Prop(string name, long value) => Key(name).Value(value);
    public Json Prop(string name, double value) => Key(name).Value(value);
    public Json Prop(string name, float value) => Key(name).Value((double)value);
    public Json Prop(string name, bool value) => Key(name).Value(value);
    public Json NullProp(string name) => Key(name).Null();

    private void WriteString(string value)
    {
        _sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '"': _sb.Append("\\\""); break;
                case '\\': _sb.Append("\\\\"); break;
                case '\b': _sb.Append("\\b"); break;
                case '\f': _sb.Append("\\f"); break;
                case '\n': _sb.Append("\\n"); break;
                case '\r': _sb.Append("\\r"); break;
                case '\t': _sb.Append("\\t"); break;
                default:
                    if (c < 0x20 || c == 0x7f)
                    {
                        _sb.Append("\\u");
                        _sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        _sb.Append(c);
                    }
                    break;
            }
        }
        _sb.Append('"');
    }
}
