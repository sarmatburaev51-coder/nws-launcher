using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using NWSLauncher.Models;

namespace NWSLauncher.Services;

/// <summary>
/// Промокоды NWS. Каталог приходит из Data/promo_codes.json (сначала GitHub, затем
/// локальный кэш/встроенная копия). Активации и баллы лежат в общем с игрой файле
/// %LOCALAPPDATA%\NWSLauncher\promo_wallet.json.
/// </summary>
public sealed class PromoService
{
    public const string DefaultCatalogUrl =
        "https://raw.githubusercontent.com/sarmatburaev51-coder/nws-launcher/main/Data/promo_codes.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _stateDirectory;

    public PromoService(string stateDirectory)
    {
        _stateDirectory = Path.GetFullPath(stateDirectory);
        Directory.CreateDirectory(_stateDirectory);
    }

    public string StateDirectory => _stateDirectory;
    public string CatalogPath => Path.Combine(_stateDirectory, "promo_catalog.json");
    public string WalletPath => Path.Combine(_stateDirectory, "promo_wallet.json");

    public static string DefaultBundledCatalogPath =>
        Path.Combine(AppContext.BaseDirectory, "Data", "promo_codes.json");

    public static string NormalizeCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }
        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw.Trim().ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }
        return builder.ToString();
    }

    public PromoCatalog LoadBundledCatalog()
    {
        try
        {
            if (File.Exists(DefaultBundledCatalogPath))
            {
                var bundled = JsonSerializer.Deserialize<PromoCatalog>(
                    File.ReadAllText(DefaultBundledCatalogPath), ReadOptions);
                if (bundled != null)
                {
                    Sanitize(bundled);
                    return bundled;
                }
            }
        }
        catch
        {
            // Повреждённый файл не должен ломать запуск лаунчера.
        }

        return new PromoCatalog
        {
            Version = 1,
            Codes = new List<PromoCodeDefinition>
            {
                new() { Code = "NWS2026", Title = "Первый сон", Description = "Стартовый промокод NWS.", Points = 100 },
                new() { Code = "DREAMS", Title = "Сновидец", Description = "Бонус за интерес к истории.", Points = 50 }
            }
        };
    }

    public PromoCatalog LoadCachedCatalog()
    {
        try
        {
            if (File.Exists(CatalogPath))
            {
                var cached = JsonSerializer.Deserialize<PromoCatalog>(
                    File.ReadAllText(CatalogPath), ReadOptions);
                if (cached != null)
                {
                    Sanitize(cached);
                    if (cached.Codes.Count > 0)
                    {
                        return cached;
                    }
                }
            }
        }
        catch
        {
            // Ниже используем встроенную копию.
        }
        return LoadBundledCatalog();
    }

    /// <summary>Загружает свежий каталог и кэширует его для игры. При любой ошибке возвращает кэш.</summary>
    public async Task<(PromoCatalog Catalog, bool FromNetwork)> RefreshCatalogAsync(
        string? source = null, CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(source) ? DefaultCatalogUrl : source!;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NWSLauncher/1.3");
            var json = await client.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
            var catalog = JsonSerializer.Deserialize<PromoCatalog>(json, ReadOptions);
            if (catalog != null)
            {
                Sanitize(catalog);
                if (catalog.Codes.Count > 0)
                {
                    Directory.CreateDirectory(_stateDirectory);
                    var temp = CatalogPath + ".tmp";
                    await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(catalog, WriteOptions),
                        new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
                    File.Move(temp, CatalogPath, true);
                    return (catalog, true);
                }
            }
        }
        catch
        {
            // Нет сети/GitHub недоступен — работаем с кэшем или встроенным каталогом.
        }
        return (LoadCachedCatalog(), false);
    }

    public PromoWallet LoadWallet()
    {
        try
        {
            if (File.Exists(WalletPath))
            {
                var wallet = JsonSerializer.Deserialize<PromoWallet>(
                    File.ReadAllText(WalletPath), ReadOptions);
                if (wallet != null)
                {
                    wallet.Redeemed ??= new List<PromoRedemption>();
                    if (wallet.Points < 0)
                    {
                        wallet.Points = 0;
                    }
                    return wallet;
                }
            }
        }
        catch
        {
            // Повреждённый кошелёк не должен ронять лаунчер.
        }
        return new PromoWallet();
    }

    public bool SaveWallet(PromoWallet wallet)
    {
        try
        {
            Directory.CreateDirectory(_stateDirectory);
            var temp = WalletPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(wallet, WriteOptions), new UTF8Encoding(false));
            File.Move(temp, WalletPath, true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public PromoRedeemResult Redeem(PromoCatalog catalog, string? rawCode, DateTimeOffset? now = null)
    {
        var normalized = NormalizeCode(rawCode);
        if (normalized.Length == 0)
        {
            return new PromoRedeemResult { Message = "Введите промокод." };
        }

        var definition = catalog.Codes.FirstOrDefault(
            c => c.Active && NormalizeCode(c.Code) == normalized)
            ?? catalog.Codes.FirstOrDefault(c => NormalizeCode(c.Code) == normalized);
        if (definition == null)
        {
            return new PromoRedeemResult { Message = "Промокод не найден. Проверьте написание." };
        }
        if (!definition.Active)
        {
            return new PromoRedeemResult { Message = "Этот промокод сейчас отключён." };
        }

        var current = now ?? DateTimeOffset.UtcNow;
        if (definition.StartsAt is { } startsAt && current < startsAt)
        {
            return new PromoRedeemResult
            {
                Message = $"Промокод станет доступен {startsAt.ToLocalTime():dd.MM.yyyy в HH:mm}."
            };
        }
        if (definition.ExpiresAt is { } expiresAt && current > expiresAt)
        {
            return new PromoRedeemResult { Message = "Срок действия промокода истёк." };
        }

        var wallet = LoadWallet();
        if (wallet.Redeemed.Any(r => NormalizeCode(r.Code) == normalized))
        {
            return new PromoRedeemResult { Message = "Этот промокод уже активирован на этом компьютере." };
        }

        var points = Math.Max(0, definition.Points);
        var canonical = definition.Code.Trim().ToUpperInvariant();
        wallet.Redeemed.Add(new PromoRedemption
        {
            Code = canonical,
            Title = string.IsNullOrWhiteSpace(definition.Title) ? canonical : definition.Title,
            Points = points,
            RedeemedAt = current
        });
        wallet.Points += points;
        if (!SaveWallet(wallet))
        {
            return new PromoRedeemResult { Message = "Не удалось сохранить активацию. Проверьте доступ к папке данных." };
        }

        var title = string.IsNullOrWhiteSpace(definition.Title) ? canonical : definition.Title;
        var message = string.IsNullOrWhiteSpace(definition.SuccessMessage)
            ? $"Промокод «{title}» активирован: +{points} баллов."
            : definition.SuccessMessage;
        return new PromoRedeemResult
        {
            Success = true,
            Message = message
        };
    }

    private static void Sanitize(PromoCatalog catalog)
    {
        catalog.Codes ??= new List<PromoCodeDefinition>();
        catalog.Codes.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Code));
        foreach (var code in catalog.Codes)
        {
            code.Code = code.Code.Trim().ToUpperInvariant();
            code.Title = code.Title?.Trim() ?? "";
            code.Description = code.Description?.Trim() ?? "";
            code.SuccessMessage = code.SuccessMessage?.Trim() ?? "";
            code.Points = Math.Max(0, code.Points);
        }
    }
}
