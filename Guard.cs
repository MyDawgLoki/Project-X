using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;

sealed class Guard : IDisposable
{
    // The Rust build exports the same decision function used by the preview.
#if RUST
    [DllImport("project_x_core.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int evaluate(int locked, long age, int matches);
#else
    static int evaluate(int locked, long age, int matches)
    {
        if (locked != 0 || age < 0 || age >= 30000) return 0;
        return matches == 1 ? 1 : -1;
    }
#endif
    readonly byte[] salt = RandomNumberGenerator.GetBytes(16);
    byte[] verifier;
    byte[] digest;
    byte[] sealedText;
    long copied;
    volatile RSA hardware;
    volatile bool disposed;
    public bool Locked { get; private set; }
    // Set when the last Check saw a different clipboard. The token is cleared but the session stays unlocked.
    public bool Mismatch { get; private set; }
    public bool Hardware => hardware != null;
    public bool Ready => verifier != null;
    public bool Pending => digest != null;

    public Guard(bool probe)
    {
        if (probe) hardware = CreateHardware();
    }

    // Creating a TPM key can take seconds, so the browser probes it off the UI thread.
    public Task ProbeAsync() => Task.Run(() =>
    {
        var key = CreateHardware();
        if (disposed || hardware != null) { key?.Dispose(); return; }
        hardware = key;
    });

    // Session guard for checked paste. A random verifier replaces the old 600,000-iteration
    // PBKDF2 of an unused random password that blocked the UI thread.
    public void Start()
    {
        verifier ??= RandomNumberGenerator.GetBytes(32);
        Locked = false;
    }

    static RSA CreateHardware()
    {
        try
        {
            var options = new CngKeyCreationParameters {
                Provider = CngProvider.MicrosoftPlatformCryptoProvider,
                ExportPolicy = CngExportPolicies.None,
                KeyUsage = CngKeyUsages.Decryption
            };
            options.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), 0));
            using var key = CngKey.Create(CngAlgorithm.Rsa, null, options);
            if (key.Provider != CngProvider.MicrosoftPlatformCryptoProvider ||
                key.ExportPolicy != CngExportPolicies.None) return null;
            using var trial = new RSACng(key);
            var encrypted = trial.Encrypt(new byte[]{42}, RSAEncryptionPadding.OaepSHA256);
            if (trial.Decrypt(encrypted, RSAEncryptionPadding.OaepSHA256)[0] == 42)
                return new RSACng(key);
        }
        catch (CryptographicException) { }
        catch (NotSupportedException) { }
        return null;
    }

    public bool Authenticate(string phrase)
    {
        if (phrase.Length < 12) return false;
        var candidate = Rfc2898DeriveBytes.Pbkdf2(phrase, salt, 600000, HashAlgorithmName.SHA256, 32);
        if (!Ready) verifier = candidate;
        else
        {
            bool valid = CryptographicOperations.FixedTimeEquals(verifier, candidate);
            CryptographicOperations.ZeroMemory(candidate);
            if (!valid) return false;
        }
        Locked = false;
        return true;
    }

    public void Arm(string text, long now, bool privateMode)
    {
        if (Locked || !Ready || string.IsNullOrEmpty(text)) throw new InvalidOperationException();
        Clear();
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        try
        {
            if (privateMode)
            {
                if (!Hardware || bytes.Length > 190) throw new InvalidOperationException();
                sealedText = hardware.Encrypt(bytes, RSAEncryptionPadding.OaepSHA256);
            }
            digest = SHA256.HashData(bytes);
            copied = now;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public string Check(string proposed, long now)
    {
        Mismatch = false;
        if (!Pending || Locked) return null;
        try
        {
            if (now - copied >= 30000 || now < copied) return null;
            var bytes = sealedText == null ? Encoding.UTF8.GetBytes(proposed)
                : hardware.Decrypt(sealedText, RSAEncryptionPadding.OaepSHA256);
            try
            {
                var equal = CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), digest);
                int decision = evaluate(Locked ? 1 : 0, now - copied, equal ? 1 : 0);
                if (decision < 0) Mismatch = true;
                return decision == 1 ? Encoding.UTF8.GetString(bytes) : null;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { Clear(); }
    }
    public bool Expired(long now) => Pending && now - copied >= 30000;
    public void Clear()
    {
        if (digest != null) CryptographicOperations.ZeroMemory(digest);
        if (sealedText != null) CryptographicOperations.ZeroMemory(sealedText);
        digest = sealedText = null;
    }
    public void Lock() { Locked = true; Clear(); }
    public void Dispose()
    {
        Lock();
        disposed = true;
        if (Ready) CryptographicOperations.ZeroMemory(verifier);
        hardware?.Dispose();
    }
}
