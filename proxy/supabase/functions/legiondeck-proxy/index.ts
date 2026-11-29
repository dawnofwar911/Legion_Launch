// LegionDeck API proxy (Supabase Edge Function "legiondeck-proxy").
// Holds the SteamGridDB, IsThereAnyDeal and IGDB (Twitch) keys as function secrets so
// LegionDeck users don't need their own. Only the endpoints LegionDeck uses are allowed.
//
// Secrets: SGDB_KEY, ITAD_KEY, IGDB_CLIENT_ID, IGDB_CLIENT_SECRET
//
// Routes (prefix is the function URL, e.g. https://<ref>.supabase.co/functions/v1/legiondeck-proxy):
//   GET  /sgdb/<path>          -> https://www.steamgriddb.com/api/v2/<path>     (Bearer SGDB_KEY)
//   GET  /itad/<path>?...      -> https://api.isthereanydeal.com/<path>?...&key=ITAD_KEY
//   POST /itad/<path>?...      -> same, body passed through
//   POST /igdb/<endpoint>      -> https://api.igdb.com/v4/<endpoint>            (Client-ID + Twitch app token)

const SGDB_ALLOWED = [/^search\/autocomplete\//, /^grids\/(game|steam)\//, /^heroes\/(game|steam)\//, /^logos\/(game|steam)\//, /^icons\/(game|steam)\//, /^games\/(id|steam)\//];
const ITAD_ALLOWED = [/^games\/search\/v1$/, /^games\/subs\/v1$/, /^games\/lookup\/v1$/, /^games\/prices\/v\d$/, /^games\/info\/v\d$/];
const IGDB_ALLOWED = new Set(["games", "covers", "artworks", "screenshots", "search", "game_videos", "genres", "platforms"]);

// Simple per-IP rate limit (per function instance): 120 requests/minute.
const hits = new Map<string, { n: number; reset: number }>();
function limited(ip: string): boolean {
  const now = Date.now();
  const h = hits.get(ip);
  if (!h || now > h.reset) { hits.set(ip, { n: 1, reset: now + 60_000 }); return false; }
  h.n++;
  return h.n > 120;
}

let igdbToken: { value: string; expires: number } | null = null;
async function getIgdbToken(): Promise<string> {
  if (igdbToken && Date.now() < igdbToken.expires - 60_000) return igdbToken.value;
  const id = Deno.env.get("IGDB_CLIENT_ID")!, secret = Deno.env.get("IGDB_CLIENT_SECRET")!;
  const r = await fetch(`https://id.twitch.tv/oauth2/token?client_id=${id}&client_secret=${secret}&grant_type=client_credentials`, { method: "POST" });
  if (!r.ok) throw new Error(`twitch token ${r.status}`);
  const j = await r.json();
  igdbToken = { value: j.access_token, expires: Date.now() + j.expires_in * 1000 };
  return igdbToken.value;
}

function json(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

function passthrough(r: Response) {
  return new Response(r.body, { status: r.status, headers: { "Content-Type": r.headers.get("Content-Type") ?? "application/json", "Cache-Control": "public, max-age=3600" } });
}

Deno.serve(async (req) => {
  const ip = req.headers.get("x-forwarded-for")?.split(",")[0].trim() ?? "unknown";
  if (limited(ip)) return json(429, { error: "rate limited" });

  const url = new URL(req.url);
  // Path after the function name: /legiondeck-proxy/<service>/<rest>
  const parts = url.pathname.split("/").filter(Boolean);
  const fi = parts.indexOf("legiondeck-proxy");
  const [service, ...restParts] = fi >= 0 ? parts.slice(fi + 1) : parts;
  const rest = restParts.join("/");

  try {
    if (service === "sgdb" && req.method === "GET") {
      if (!SGDB_ALLOWED.some((r) => r.test(rest))) return json(403, { error: "endpoint not allowed" });
      const r = await fetch(`https://www.steamgriddb.com/api/v2/${rest}${url.search}`, {
        headers: { Authorization: `Bearer ${Deno.env.get("SGDB_KEY")}` },
      });
      return passthrough(r);
    }

    if (service === "itad" && (req.method === "GET" || req.method === "POST")) {
      if (!ITAD_ALLOWED.some((r) => r.test(rest))) return json(403, { error: "endpoint not allowed" });
      const q = new URLSearchParams(url.search);
      q.delete("key");
      q.set("key", Deno.env.get("ITAD_KEY")!);
      const r = await fetch(`https://api.isthereanydeal.com/${rest}?${q}`, {
        method: req.method,
        headers: { "Content-Type": req.headers.get("Content-Type") ?? "application/json" },
        body: req.method === "POST" ? await req.text() : undefined,
      });
      return passthrough(r);
    }

    if (service === "igdb" && req.method === "POST") {
      if (!IGDB_ALLOWED.has(rest)) return json(403, { error: "endpoint not allowed" });
      const token = await getIgdbToken();
      const r = await fetch(`https://api.igdb.com/v4/${rest}`, {
        method: "POST",
        headers: { "Client-ID": Deno.env.get("IGDB_CLIENT_ID")!, Authorization: `Bearer ${token}`, "Content-Type": "text/plain" },
        body: await req.text(),
      });
      return passthrough(r);
    }

    if (service === "health") return json(200, { ok: true, sgdb: !!Deno.env.get("SGDB_KEY"), itad: !!Deno.env.get("ITAD_KEY"), igdb: !!Deno.env.get("IGDB_CLIENT_ID") });
    return json(404, { error: "unknown route" });
  } catch (e) {
    return json(502, { error: String(e) });
  }
});
