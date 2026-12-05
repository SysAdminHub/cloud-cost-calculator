using System.Security.Cryptography;
using System.Text.Json;

namespace CloudCostCalculator.Server.Admin;

/// <summary>
/// Holds the admin credentials (password hash + TOTP secret) in admin.json inside the data directory -
/// never in the Git repository or in environment variables. Deleting admin.json starts the setup again.
/// </summary>
public sealed class AdminStore
{
    public const string FileName = "admin.json";

    private readonly string _path;
    private readonly ILogger<AdminStore> _logger;
    private readonly object _lock = new();
    private Credentials? _credentials;
    private string? _setupToken;
    private string? _pendingTotpSecret;
    private long _lastUsedStep;

    private sealed record Credentials(string PasswordHash, string TotpSecret, DateTime CreatedUtc);

    public AdminStore(string dataDir, ILogger<AdminStore> logger)
    {
        _path = Path.Combine(dataDir, FileName);
        _logger = logger;
        if (File.Exists(_path))
            _credentials = JsonSerializer.Deserialize<Credentials>(File.ReadAllText(_path));
    }

    public bool IsConfigured
    {
        get { lock (_lock) return _credentials is not null; }
    }

    /// <summary>Creates a one-time setup token and writes it to the log. Only needed while no admin exists.</summary>
    public void AnnounceSetupIfNeeded()
    {
        lock (_lock)
        {
            if (_credentials is not null) return;
            _setupToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }

        _logger.LogWarning(
            "No admin account yet. Open /admin/setup and enter this one-time setup token: {Token} " +
            "(valid until the setup is done or the app restarts)", _setupToken);
    }

    /// <summary>Step 1 of the setup: check the token and create a new TOTP secret for the QR code.</summary>
    public string? StartSetup(string? token)
    {
        lock (_lock)
        {
            if (_credentials is not null || !TokenMatches(token)) return null;
            _pendingTotpSecret = Totp.GenerateSecret();
            return _pendingTotpSecret;
        }
    }

    /// <summary>Step 2 of the setup: check token and the first code from the app, then store hash + secret.</summary>
    public bool CompleteSetup(string? token, string password, string? code)
    {
        lock (_lock)
        {
            if (_credentials is not null || !TokenMatches(token) || _pendingTotpSecret is null) return false;
            if (Totp.Verify(_pendingTotpSecret, code, DateTimeOffset.UtcNow) is not { } step) return false;

            var credentials = new Credentials(PasswordHasher.Hash(password), _pendingTotpSecret, DateTime.UtcNow);
            File.WriteAllText(_path, JsonSerializer.Serialize(credentials, new JsonSerializerOptions { WriteIndented = true }));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);   // chmod 600

            _credentials = credentials;
            _setupToken = null;
            _pendingTotpSecret = null;
            _lastUsedStep = step;
        }

        _logger.LogInformation("Admin account created. The setup page is now disabled.");
        return true;
    }

    /// <summary>Checks password and code. Each code works only once (no replay within its 90 second window).</summary>
    public bool VerifyLogin(string? password, string? code)
    {
        Credentials? credentials;
        lock (_lock) credentials = _credentials;
        if (credentials is null || string.IsNullOrEmpty(password)) return false;

        // PBKDF2 takes a moment on purpose; it runs outside the lock.
        var passwordOk = PasswordHasher.Verify(password, credentials.PasswordHash);
        var step = Totp.Verify(credentials.TotpSecret, code, DateTimeOffset.UtcNow);
        if (!passwordOk || step is null) return false;

        lock (_lock)
        {
            if (step <= _lastUsedStep) return false;
            _lastUsedStep = step.Value;
            return true;
        }
    }

    private bool TokenMatches(string? token) =>
        _setupToken is not null && token is not null &&
        CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(_setupToken), System.Text.Encoding.UTF8.GetBytes(token.Trim()));
}
