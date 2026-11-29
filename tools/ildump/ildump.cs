using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using System.Text;

class P {
  static Dictionary<short, OpCode> ops = new Dictionary<short, OpCode>();
  static string[] dirs;
  static void Main(string[] a) {
    foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)) { var o = (OpCode)f.GetValue(null); ops[o.Value] = o; }
    dirs = a[1].Split(';');
    AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
      var n = new AssemblyName(e.Name).Name;
      foreach (var d in dirs) { var p = Path.Combine(d, n + ".dll"); if (File.Exists(p)) return Assembly.LoadFrom(p); p = Path.Combine(d, n + ".exe"); if (File.Exists(p)) return Assembly.LoadFrom(p); }
      return null;
    };
    var asm = Assembly.LoadFrom(a[0]);
    var filter = a.Length > 2 ? a[2].Split(',') : new string[0];
    Type[] types;
    try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
    var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    foreach (var t in types) {
      MethodBase[] ms;
      try { ms = t.GetMethods(flags).Cast<MethodBase>().Concat(t.GetConstructors(flags)).ToArray(); } catch { continue; }
      foreach (var m in ms) {
        string txt;
        try { txt = Dump(m); } catch (Exception ex) { continue; }
        if (txt == null) continue;
        bool nameOnly = a.Length > 3;
        if (filter.Length == 0 || filter.Any(x => (!nameOnly && txt.Contains(x)) || (t.FullName + "." + m.Name).EndsWith(x)))
          Console.WriteLine("### " + t.FullName + "::" + m.Name + "\n" + txt);
      }
    }
  }
  static string Dump(MethodBase m) {
    var body = m.GetMethodBody(); if (body == null) return null;
    var il = body.GetILAsByteArray(); var mod = m.Module; var sb = new StringBuilder();
    int i = 0;
    while (i < il.Length) {
      int start = i; OpCode op;
      if (il[i] == 0xFE) { op = ops[(short)(0xFE00 | il[i + 1])]; i += 2; } else { op = ops[(short)il[i]]; i++; }
      string arg = "";
      switch (op.OperandType) {
        case OperandType.InlineNone: break;
        case OperandType.ShortInlineBrTarget: arg = "->" + (i + 1 + (sbyte)il[i]).ToString("X4"); i += 1; break;
        case OperandType.ShortInlineI: arg = ((sbyte)il[i]).ToString(); i += 1; break;
        case OperandType.ShortInlineVar: arg = il[i].ToString(); i += 1; break;
        case OperandType.InlineVar: arg = BitConverter.ToInt16(il, i).ToString(); i += 2; break;
        case OperandType.InlineI: arg = BitConverter.ToInt32(il, i).ToString(); i += 4; break;
        case OperandType.InlineBrTarget: arg = "->" + (i + 4 + BitConverter.ToInt32(il, i)).ToString("X4"); i += 4; break;
        case OperandType.InlineI8: arg = BitConverter.ToInt64(il, i).ToString(); i += 8; break;
        case OperandType.ShortInlineR: arg = BitConverter.ToSingle(il, i).ToString(); i += 4; break;
        case OperandType.InlineR: arg = BitConverter.ToDouble(il, i).ToString(); i += 8; break;
        case OperandType.InlineSwitch: { int n = BitConverter.ToInt32(il, i); i += 4; var tg = new List<string>(); int bse = i + 4 * n; for (int k = 0; k < n; k++) { tg.Add((bse + BitConverter.ToInt32(il, i)).ToString("X4")); i += 4; } arg = "(" + string.Join(",", tg) + ")"; break; }
        case OperandType.InlineString: { int tok = BitConverter.ToInt32(il, i); i += 4; try { arg = "\"" + mod.ResolveString(tok) + "\""; } catch { arg = "str?"; } break; }
        default: {
          int tok = BitConverter.ToInt32(il, i); i += 4;
          try { var mm = mod.ResolveMember(tok, m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null, m.IsGenericMethod ? m.GetGenericArguments() : null); arg = (mm.DeclaringType != null ? mm.DeclaringType.Name + "." : "") + mm.Name; } catch { arg = "tok" + tok.ToString("X8"); }
          break; }
      }
      sb.Append("  ").Append(start.ToString("X4")).Append(' ').Append(op.Name).Append(' ').Append(arg).Append('\n');
    }
    return sb.ToString();
  }
}
