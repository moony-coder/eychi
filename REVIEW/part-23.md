# Part 23: Server for keys and payment — DESIGN PROPOSAL (awaiting approval)

**Status:** Design proposal ONLY — no server/auth/payment code written yet, zero secrets in repository (per Notes for Helium).

## Goal
Teachers should never have to sign up at DeepSeek or paste an API key. The real DeepSeek API key stays strictly on the server.

## Proposed Architecture
```text
Desktop app (Eychi, WPF)
   │  HTTPS + short-lived user JWT (stored via Windows DPAPI, never plain text)
   ▼
Small API Proxy Server (ASP.NET Core minimal API or Cloudflare Worker)
   ├── /auth/*          (sign in / magic link / Telegram login / token refresh / revoke)
   ├── /v1/chat         (proxies ONLY to DeepSeek `deepseek-flash` with streaming SSE)
   ├── /usage           (returns today's spent USD / remaining quota)
   ├── /billing/*       (Payme / Click webhook handlers for Uzbekistan UZS subscriptions)
   └── /account/data    (DELETE /account/data -> deletes user row, usage logs, sessions)
   │
   ├── Server env secret: DEEPSEEK_API_KEY (never returned to clients, never committed)
   └── Database: Postgres (Supabase or managed Postgres)
        ├── users (id, email_or_tg_id, plan, created_at, privacy_version)
        ├── usage_daily (user_id, day_utc, tokens_hit, tokens_miss, tokens_out, cost_usd)
        └── payments (id, user_id, provider, external_tx_id, amount_uzs, status, period_end)
```

## Key Security & Cost Controls
1. **No client-side key:** Desktop app sends bearer session token only; server injects `DEEPSEEK_API_KEY`.
2. **Hard quotas enforced server-side (atomic DB check before forwarding):**
   - Free trial: capped daily USD / request count (e.g. `$0.10/day`, 50 requests/day).
   - Paid teacher plan: configurable monthly/daily ceiling + per-minute rate limit.
   - Server enforces `model = "deepseek-flash"` and `max_tokens <= 8000` (client cannot swap model or blow budget).
3. **Zero content logging by default:** Proxy streams SSE straight through without storing prompts, screenshots, or student files on disk/DB. Only numeric token counts and cost rows are persisted.
4. **BYOK mode preserved:** Advanced users can still choose local DPAPI `deepseek.key` without creating an account.

## Open Decisions Needed From You Before Coding
1. **Hosting stack:** ASP.NET Core container (Fly.io / Railway / VPS in Uzbekistan/region) vs serverless (Cloudflare Worker / Vercel)? *(Note: Uzbekistan data-residency requirements in Part 24 may require hosting personal data inside Uzbekistan!)*
2. **Login method:** Phone OTP / Telegram Bot login / Email magic link?
3. **Payment provider:** Payme, Click, Uzum, or manual trial codes first for beta (Part 27)?
4. **Pricing & quota tiers:** Free trial daily USD cap and monthly UZS price?
5. **Confirm whether you want BYOK kept alongside account login.**
