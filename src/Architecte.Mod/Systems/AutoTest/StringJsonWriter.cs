using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Colossal.UI.Binding;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>IJsonWriter that builds the JSON text an info section would send to the UI (the game's JsonWriter
    /// writes into a native binder). TypeBegin(name) becomes {"__Type": name, ...} like the game's binding.</summary>
    public sealed class StringJsonWriter : IJsonWriter
    {
        private readonly StringBuilder m_Sb = new StringBuilder();
        // Per open container: has it got an element yet? (for commas)
        private readonly Stack<bool> m_HasItem = new Stack<bool>();
        private bool m_AfterName;

        public string debugName => "Architecte.StringJsonWriter";

        public override string ToString() => m_Sb.ToString();

        private void BeforeValue()
        {
            if (m_AfterName) { m_AfterName = false; return; }
            if (m_HasItem.Count == 0) return;
            if (m_HasItem.Peek()) m_Sb.Append(',');
            m_HasItem.Pop();
            m_HasItem.Push(true);
        }

        private void Open(char c) { BeforeValue(); m_Sb.Append(c); m_HasItem.Push(false); }
        private void Close(char c) { m_HasItem.Pop(); m_Sb.Append(c); }

        public void TypeBegin(string name)
        {
            Open('{');
            PropertyName("__Type");
            Write(name);
        }

        public void TypeEnd() => Close('}');
        public void MapBegin(uint size) => Open('{');
        public void MapEnd() => Close('}');
        public void ArrayBegin(uint size) => Open('[');
        public void ArrayEnd() => Close(']');

        public void PropertyName(string name)
        {
            BeforeValue();
            Str(name);
            m_Sb.Append(':');
            m_AfterName = true;
        }

        public void WriteNull() { BeforeValue(); m_Sb.Append("null"); }
        public void Write(bool value) { BeforeValue(); m_Sb.Append(value ? "true" : "false"); }
        public void Write(int value) { BeforeValue(); m_Sb.Append(value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(uint value) { BeforeValue(); m_Sb.Append(value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(long value) { BeforeValue(); m_Sb.Append(value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(ulong value) { BeforeValue(); m_Sb.Append(value.ToString(CultureInfo.InvariantCulture)); }
        public void Write(float value) { BeforeValue(); m_Sb.Append(value.ToString("R", CultureInfo.InvariantCulture)); }
        public void Write(double value) { BeforeValue(); m_Sb.Append(value.ToString("R", CultureInfo.InvariantCulture)); }
        public void Write(string value) { BeforeValue(); if (value == null) m_Sb.Append("null"); else Str(value); }

        private void Str(string s)
        {
            m_Sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': m_Sb.Append("\\\""); break;
                    case '\\': m_Sb.Append("\\\\"); break;
                    case '\n': m_Sb.Append("\\n"); break;
                    case '\r': m_Sb.Append("\\r"); break;
                    case '\t': m_Sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) m_Sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else m_Sb.Append(c);
                        break;
                }
            }
            m_Sb.Append('"');
        }
    }
}
