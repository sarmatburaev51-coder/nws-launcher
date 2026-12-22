namespace NWSLauncher.Models;

/// <summary>Каталог публичных промокодов. Лежит в Data/promo_codes.json и обновляется с GitHub.</summary>
public sealed class PromoCatalog
{
    public int Version { get; set; } = 1;
    public List<PromoCodeDefinition> Codes { get; set; } = new();
}

public sealed class PromoCodeDefinition
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Points { get; set; }
    public bool Active { get; set; } = true;
    public string SuccessMessage { get; set; } = "";
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>Общий кошелёк лаунчера и игры: %LOCALAPPDATA%\NWSLauncher\promo_wallet.json.</summary>
public sealed class PromoWallet
{
    public int Version { get; set; } = 1;
    public int Points { get; set; }
    public List<PromoRedemption> Redeemed { get; set; } = new();
}

public sealed class PromoRedemption
{
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public int Points { get; set; }
    public DateTimeOffset RedeemedAt { get; set; }
}

public sealed class PromoRedeemResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
}
