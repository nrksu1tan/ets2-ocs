using System.Text;

namespace Ocs.Sii;

public static class SiiText
{
    public static string Unit(SiiUnit u)
    {
        var sb = new StringBuilder();
        sb.Append(u.TypeName).Append(" : ").Append(u.Id).Append(" {\n");
        foreach (var f in u.Fields)
        {
            if (f.IsArray)
            {
                sb.Append(' ').Append(f.Name).Append(": ").Append(f.Values.Length).Append('\n');
                for (int i = 0; i < f.Values.Length; i++)
                    sb.Append(' ').Append(f.Name).Append('[').Append(i).Append("]: ").Append(Quote(f.Type, f.Values[i])).Append('\n');
            }
            else sb.Append(' ').Append(f.Name).Append(": ").Append(Quote(f.Type, f.Value)).Append('\n');
        }
        return sb.Append('}').ToString();
    }

    static string Quote(int type, string v) =>
        type is BsiiType.Utf8String or BsiiType.ArrUtf8String ? "\"" + v.Replace("\"", "\\\"") + "\"" : v;
}
