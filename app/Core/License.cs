using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace TaspaMix;

// Ключ активации taspaMIX, привязанный к одному компьютеру (тот же формат, что в Mac-версии).
// Код компьютера WIN-XXXX-XXXX = SHA256("taspamix-machine|" + MachineGuid), 40 бит в base32.
// Ключ: TASPA1-<base64url(текст + 64 байта подписи ECDSA P-256)>, текст = "1|ГГГГММДД|WIN-XXXX-XXXX|Имя".

public record LicenseInfo(string Name, string Machine, DateTime? Issued, string Key);

public enum LicenseStatus { Ok, OtherMachine, Invalid }

public static class MachineID
{
    public static readonly string Code = Compute();
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    static string Compute()
    {
        string raw = null;
        try
        {
            using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            raw = k?.GetValue("MachineGuid") as string;
        }
        catch { }
        raw ??= Environment.MachineName;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("taspamix-machine|" + raw.ToLowerInvariant()));
        ulong v = 0;
        for (int i = 0; i < 5; i++) v = (v << 8) | digest[i];
        var sb = new StringBuilder();
        for (int i = 7; i >= 0; i--) sb.Append(Alphabet[(int)((v >> (i * 5)) & 31)]);
        var s = sb.ToString();
        return $"WIN-{s[..4]}-{s[4..]}";
    }
}

public static class LicenseCheck
{
    public const string Prefix = "TASPA1-";

    public static (LicenseStatus Status, LicenseInfo Info) Verify(string raw, string machine = null)
    {
        machine ??= MachineID.Code;
        if (string.IsNullOrEmpty(LicensePublicKey.Base64) || string.IsNullOrWhiteSpace(raw)) return (LicenseStatus.Invalid, null);
        try
        {
            var pub = Convert.FromBase64String(LicensePublicKey.Base64);
            if (pub.Length != 64) return (LicenseStatus.Invalid, null);
            using var ec = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = pub[..32], Y = pub[32..] }
            });
            var cleaned = new string(raw.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (!cleaned.ToUpperInvariant().StartsWith(Prefix)) return (LicenseStatus.Invalid, null);
            var body = cleaned[Prefix.Length..];
            var blob = Base64UrlDecode(body);
            if (blob == null || blob.Length <= 64) return (LicenseStatus.Invalid, null);
            var payload = blob[..^64];
            var sig = blob[^64..];
            if (!ec.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return (LicenseStatus.Invalid, null);
            var text = Encoding.UTF8.GetString(payload);
            var parts = text.Split('|', 4);
            if (parts.Length != 4 || parts[0] != "1") return (LicenseStatus.Invalid, null);
            var name = parts[3].Trim();
            if (name.Length == 0) return (LicenseStatus.Invalid, null);
            if (parts[2] != machine) return (LicenseStatus.OtherMachine, null);
            DateTime? issued = DateTime.TryParseExact(parts[1], "yyyyMMdd", null, System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
            return (LicenseStatus.Ok, new LicenseInfo(name, parts[2], issued, Prefix + body));
        }
        catch { return (LicenseStatus.Invalid, null); }
    }

    static byte[] Base64UrlDecode(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        while (t.Length % 4 != 0) t += "=";
        try { return Convert.FromBase64String(t); } catch { return null; }
    }
}

public class LicenseStore
{
    public static readonly LicenseStore Shared = new();
    public const int TrialDays = 7;
    public const string ContactName = "@zhumataeve";
    public const string ContactURL = "https://www.instagram.com/zhumataeve";
    static readonly string TrialFile = Path.Combine(Store.Dir, ".trial");
    const string RegPath = @"Software\taspaMIX";

    public LicenseInfo Info { get; private set; }
    public DateTime? TrialStart { get; private set; }
    /// Программа открыта. Решается при запуске и не снимается до выхода.
    public bool Unlocked { get; private set; }
    public bool IsDevBuild => string.IsNullOrEmpty(LicensePublicKey.Base64);
    public event Action Changed;

    LicenseStore()
    {
        var saved = Verify(Store.ReadSetting("license"));
        if (saved.Status == LicenseStatus.Ok) Info = saved.Info;
        TrialStart = LoadTrialStart();
        double now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (now > LastSeen) SetReg("trialSeen", now.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Unlocked = IsDevBuild || Info != null || IsTrialActive;
    }

    static (LicenseStatus Status, LicenseInfo Info) Verify(string k) => LicenseCheck.Verify(k ?? "");

    double LastSeen => double.TryParse(GetReg("trialSeen"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;

    public int TrialDaysLeft
    {
        get
        {
            if (TrialStart is not DateTime start) return 0;
            var now = DateTime.UtcNow;
            double seen = LastSeen;
            if (seen > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < seen - 86400) return 0;
            var left = start.AddDays(TrialDays) - now;
            return left.TotalSeconds > 0 ? (int)Math.Ceiling(left.TotalDays) : 0;
        }
    }
    public bool IsTrialActive => Info == null && TrialDaysLeft > 0;
    public bool TrialExpired => TrialStart != null && TrialDaysLeft == 0;

    public void StartTrial()
    {
        if (TrialStart != null) return;
        TrialStart = DateTime.UtcNow;
        var s = TrialStart.Value.ToString("o");
        SetReg("trialStart", s);
        try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(TrialFile, s); File.SetAttributes(TrialFile, FileAttributes.Hidden); } catch { }
        Unlocked = true;
        Changed?.Invoke();
    }

    public LicenseStatus Activate(string key)
    {
        var r = Verify(key);
        if (r.Status != LicenseStatus.Ok) return r.Status;
        Info = r.Info;
        Store.WriteSetting("license", r.Info.Key);
        Unlocked = true;
        Changed?.Invoke();
        return LicenseStatus.Ok;
    }

    static DateTime? LoadTrialStart()
    {
        var dates = new List<DateTime>();
        foreach (var s in new[] { GetReg("trialStart"), SafeRead(TrialFile) })
            if (DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d)) dates.Add(d.ToUniversalTime());
        if (dates.Count == 0) return null;
        var first = dates.Min();
        // восстановить оба места хранения
        var iso = first.ToString("o");
        if (GetReg("trialStart") == null) SetReg("trialStart", iso);
        if (!File.Exists(TrialFile)) try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(TrialFile, iso); } catch { }
        return first;
    }

    static string SafeRead(string p) { try { return File.Exists(p) ? File.ReadAllText(p).Trim() : null; } catch { return null; } }
    static string GetReg(string name) { try { using var k = Registry.CurrentUser.OpenSubKey(RegPath); return k?.GetValue(name) as string; } catch { return null; } }
    static void SetReg(string name, string value) { try { using var k = Registry.CurrentUser.CreateSubKey(RegPath); k.SetValue(name, value); } catch { } }
}
