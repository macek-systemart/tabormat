using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Application.Security;

/// <summary>
/// The token of the first-run setup. The environment's (<see cref="SetupSettings.Token"/>) wins; otherwise the first start of an instance whose setup is
/// open makes one (192 random bits), logs it and keeps it in <c>&lt;DataPath&gt;/setup-token</c> (mode 0600), and the next starts read it from there, so the
/// operator can find it again. Only a hash of it is held in memory and it is compared in constant time.
/// </summary>
public sealed class SetupTokenStore : ISetupTokenService
{
    public const string FileName = "setup-token";

    private readonly SetupSettings _setup;
    private readonly InstanceSettings _instance;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<SetupTokenStore> _logger;
    private readonly object _gate = new();
    private byte[]? _hash;

    public SetupTokenStore(
        IOptions<SetupSettings> setup, IOptions<InstanceSettings> instance, IHostEnvironment environment, ILogger<SetupTokenStore> logger)
    {
        _setup = setup.Value;
        _instance = instance.Value;
        _environment = environment;
        _logger = logger;
    }

    private string TokenPath => Path.Combine(InstanceSettings.ResolveDataPath(_instance.DataPath, _environment.ContentRootPath), FileName);

    /// <summary>
    /// Called once at the start. While the setup is open the instance has a token; once it is closed the file of a token that is left over is deleted
    /// (a token of the environment is only held: it opens nothing while an organizer exists, and it is the way back in should the setup open again).
    /// </summary>
    public void Initialize(bool setupOpen)
    {
        lock (_gate)
        {
            var configured = _setup.Token?.Trim();
            if (!string.IsNullOrEmpty(configured))
            {
                _hash = Hash(configured);
                if (!setupOpen)
                {
                    DeleteFile();
                }
                else
                {
                    _logger.LogInformation("The first-run setup is open and uses the token of the environment (Setup__Token)");
                }

                return;
            }

            if (!setupOpen)
            {
                _hash = null;
                DeleteFile();
                return;
            }

            var path = TokenPath;
            var token = ReadFile(path);
            if (token is null)
            {
                token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
                try
                {
                    PrivateFile.WriteAllText(path, token + Environment.NewLine);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The token still works until the next start; the log has it either way.
                    _logger.LogWarning("The setup token could not be saved to {Path} ({Failure}); it is valid until the API restarts", path, ex.GetType().Name);
                }
            }

            _hash = Hash(token);
            // The one place a token is written to the log, on purpose: this line, once per start of an instance whose setup is open, and only a token the
            // instance made itself. On a platform such as Railway or Render the log is the only way to it (there is no shell and no data folder to look in).
            // A token of the environment (Setup__Token) is never logged, only that it is used (above), nothing is logged after the setup is complete
            // (Retire and a start of an instance that is set up log nothing), and no other message carries it or a token somebody typed.
            // SetupTokenStoreTests and FirstRunSetupTests (the log of a whole setup) keep it that way.
            _logger.LogWarning(
                "The first-run setup is open. Open /setup and enter the setup token {SetupToken} (it is kept in {Path}; set Setup__Token to choose your own)",
                token, path);
        }
    }

    public bool Matches(string? candidate)
    {
        byte[]? expected;
        lock (_gate)
        {
            expected = _hash;
        }

        // The same work for every candidate, a missing one included.
        var actual = Hash(candidate?.Trim() ?? string.Empty);
        return expected is not null && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public byte[]? Sign(string data)
    {
        byte[]? key;
        lock (_gate)
        {
            key = _hash;
        }

        return key is null ? null : HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));
    }

    public void Retire()
    {
        lock (_gate)
        {
            _hash = null;
            DeleteFile();
        }
    }

    private string? ReadFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var token = File.ReadAllText(path).Trim();
            return token.Length >= SetupSettings.MinimumTokenLength ? token : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The saved setup token in {Path} cannot be read ({Failure}); a new one is made", path, ex.GetType().Name);
            return null;
        }
    }

    private void DeleteFile()
    {
        var path = TokenPath;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The file of the setup token {Path} cannot be deleted ({Failure})", path, ex.GetType().Name);
        }
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
