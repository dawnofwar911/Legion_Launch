namespace LegionDeck.Core.Services;

/// <summary>
/// LegionDeck's API proxy (Supabase Edge Function in the "LegionDeck API" project). It holds
/// the SteamGridDB, IsThereAnyDeal and IGDB keys, so users don't need their own. A key the
/// user enters in Settings still takes priority. Source: proxy/supabase/functions/legiondeck-proxy.
/// </summary>
public static class LegionDeckProxy
{
    public const string BaseUrl = "https://rjaciaiptgftkicscbug.supabase.co/functions/v1/legiondeck-proxy/";
    public const string Sgdb = BaseUrl + "sgdb/";
    public const string Itad = BaseUrl + "itad/";
    public const string Igdb = BaseUrl + "igdb/";
}
