using System;
using System.IO;
using System.Text;

// Only the opening screen touches the player's file. Tests can supply a private path.
internal static class UnitRuleFile
{
    internal static UnitRules LoadDemo()
    {
        var rules = Load(Godot.ProjectSettings.GlobalizePath("user://units.json"), out string warning);
        if (warning.Length != 0) Godot.GD.PushWarning(warning);
        return rules;
    }

    internal static UnitRules Load(string path, out string warning)
    {
        warning = "";
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length > UnitRules.MaxBytes) throw new InvalidDataException("文件超过 64 KiB。");
            using var reader = new StreamReader(input, new UTF8Encoding(false, true));
            return UnitRules.Parse(reader.ReadToEnd());
        }
        catch (FileNotFoundException) { return UnitRules.Default; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        {
            warning = "读取失败，已载入默认值。点保存才会覆盖原文件。" +
                (e is InvalidDataException ? e.Message : "请检查文件编码和权限。");
            return UnitRules.Default;
        }
    }

    internal static void Save(string path, UnitRules rules)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, rules.ToJson());
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
