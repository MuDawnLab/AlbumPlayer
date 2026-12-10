using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

public sealed record ChatGptLoginResult(bool Ok, bool PlanReady, string Email, string Message);

/// <summary>
/// OpenAI official "Sign in with ChatGPT" open-source app flow (PKCE S256 + 127.0.0.1 ephemeral port callback +
/// JWKS RS256 ID token verification + Windows DPAPI local storage). 100% Native AOT safe (zero reflection).
/// Never logs or prints OAuth tokens, authorization codes, verifiers, or auth URLs.
/// </summary>
public static class ChatGptOAuth {
    public const string AuthorizeEndpoint = "https://auth.openai.com/api/accounts/authorize";
    public const string TokenEndpoint = "https://auth.openai.com/api/accounts/oauth/token";
    public const string DiscoveryEndpoint = "https://auth.openai.com/.well-known/openid-configuration";
    public const string Issuer = "https://auth.openai.com";
    public const string Resource = "https://api.openai.com/v1";
    public const string DynamicClientId = "dynamic_agent_client";
    public const string AgentNameHint = "AlbumPlayer";
    public const string Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    public const string PlanScope = "chatgpt.tokens.use.direct";
    public const string CallbackPath = "/auth/callback";
    public const string UsageUrl = "https://chatgpt.com/settings/usage";

    static readonly object StoreGate = new();
    static readonly SemaphoreSlim RefreshGate = new(1, 1);
    static readonly object DiscoveryGate = new();
    static DiscoveryDoc? cachedDiscovery;
    static TcpListener? activeListener;

    sealed class DiscoveryDoc {
        public string Issuer { get; init; } = ChatGptOAuth.Issuer;
        public string JwksUri { get; init; } = "";
        public string RevocationEndpoint { get; init; } = "";
    }

    sealed class Registration {
        public string ClientId { get; set; } = "";
        public string Email { get; set; } = "";
        public string Issuer { get; set; } = ChatGptOAuth.Issuer;
        public string Subject { get; set; } = "";
        public string ExtAgentHostId { get; set; } = "";
        public string IdToken { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public string TokenType { get; set; } = "Bearer";
        public long ExpiresIn { get; set; } = 3600;
        public long ExpiresAtMs { get; set; }
        public List<string> Scopes { get; set; } = [];
        public long SavedAtMs { get; set; }
    }

    sealed class StoreState {
        public string ActiveClientId { get; set; } = "";
        public Dictionary<string, Registration> Regs { get; } = new(StringComparer.Ordinal);
    }

    public static bool IsSignedIn(AppPaths? paths) {
        var reg = LoadActive(paths);
        return reg != null && !string.IsNullOrWhiteSpace(reg.RefreshToken);
    }

    public static bool IsPlanReady(AppPaths? paths) {
        var reg = LoadActive(paths);
        if (reg == null || string.IsNullOrWhiteSpace(reg.RefreshToken)) return false;
        return reg.Scopes.Any(s => string.Equals(s, PlanScope, StringComparison.Ordinal));
    }

    public static string GetEmail(AppPaths? paths) => LoadActive(paths)?.Email ?? "";

    public static bool HasSavedRegistration(AppPaths? paths) => LoadActive(paths) != null;

    public static void CancelPendingLogin() {
        lock (StoreGate) {
            try { activeListener?.Stop(); } catch { }
            activeListener = null;
        }
    }

    /// <summary>
    /// Opens the system browser to OpenAI's Sign in with ChatGPT page, listens on 127.0.0.1 with an OS-assigned
    /// ephemeral port (port 0), exchanges the authorization code with PKCE, verifies the ID token via JWKS RS256,
    /// and stores the tokens encrypted with Windows DPAPI in %LOCALAPPDATA%\AlbumPlayer\chatgpt-oauth.bin.
    /// </summary>
    public static async Task<ChatGptLoginResult> SignInAsync(
        AppPaths paths,
        bool otherAccount = false,
        bool forceConsent = false,
        CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(paths);
        CancelPendingLogin();

        var existing = otherAccount ? null : LoadActive(paths);
        bool isNew = existing == null || string.IsNullOrWhiteSpace(existing.ClientId);
        string clientId = isNew ? DynamicClientId : existing!.ClientId;
        string oldSub = existing?.Subject ?? "";
        string hostId = GetOrCreateHostId(paths);

        TcpListener listener;
        int port;
        try {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(4);
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return new ChatGptLoginResult(false, false, "", L.P(
                "로컬 로그인 콜백 포트를 열지 못했어요. 잠시 뒤 다시 시도해 주세요.",
                "Could not open a local callback port for sign-in. Please try again."));
        }

        lock (StoreGate) activeListener = listener;

        string redirectUri = $"http://127.0.0.1:{port}{CallbackPath}";
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = Base64Url(RandomNumberGenerator.GetBytes(24));
        string nonce = Base64Url(RandomNumberGenerator.GetBytes(24));

        var query = new List<(string K, string V)> {
            ("client_id", clientId),
        };
        if (isNew) query.Add(("agent_name_hint", AgentNameHint));
        query.Add(("ext_agent_host_id", hostId));
        if (!isNew && !string.IsNullOrWhiteSpace(existing!.IdToken)) query.Add(("id_token_hint", existing.IdToken));
        if (!isNew && !string.IsNullOrWhiteSpace(existing!.Email)) query.Add(("login_hint", existing.Email));
        query.Add(("response_type", "code"));
        query.Add(("redirect_uri", redirectUri));
        query.Add(("scope", Scope));
        query.Add(("resource", Resource));
        query.Add(("state", state));
        query.Add(("nonce", nonce));
        query.Add(("code_challenge_method", "S256"));
        query.Add(("code_challenge", challenge));
        if (forceConsent) query.Add(("prompt", "consent"));

        string authUrl = AuthorizeEndpoint + "?" + EncodeForm(query);

        try {
            Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            StopListener(listener);
            return new ChatGptLoginResult(false, false, "", L.P(
                "웹 브라우저를 열지 못했어요. 기본 브라우저 설정을 확인해 주세요.",
                "Could not open your web browser. Please check your default browser settings."));
        }

        string code;
        string cbClient;
        try {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(10));
            using var reg = timeoutCts.Token.Register(() => { try { listener.Stop(); } catch { } });

            (string Code, string CbClient, string Error)? callback = null;
            while (callback == null) {
                TcpClient tcp;
                try {
                    tcp = await listener.AcceptTcpClientAsync(timeoutCts.Token).ConfigureAwait(false);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    return new ChatGptLoginResult(false, false, "", L.P("ChatGPT 로그인을 취소했어요.", "Cancelled ChatGPT sign-in."));
                } catch (OperationCanceledException) {
                    return new ChatGptLoginResult(false, false, "", L.P(
                        "ChatGPT 로그인을 10분 동안 기다렸지만 끝나지 않았어요. 다시 시도해 주세요.",
                        "Timed out waiting 10 minutes for ChatGPT sign-in. Please try again."));
                } catch (SocketException) when (timeoutCts.IsCancellationRequested) {
                    return new ChatGptLoginResult(false, false, "", ct.IsCancellationRequested
                        ? L.P("ChatGPT 로그인을 취소했어요.", "Cancelled ChatGPT sign-in.")
                        : L.P("ChatGPT 로그인을 10분 동안 기다렸지만 끝나지 않았어요. 다시 시도해 주세요.",
                              "Timed out waiting 10 minutes for ChatGPT sign-in. Please try again."));
                }

                using (tcp) {
                    var q = await ReadCallbackQueryAsync(tcp, timeoutCts.Token).ConfigureAwait(false);
                    if (q == null) {
                        await SendHtmlResponseAsync(tcp, 404, "<p>Not found</p>").ConfigureAwait(false);
                        continue;
                    }
                    if (!q.TryGetValue("state", out string? gotState) || !CryptographicOperations.FixedTimeEquals(
                            Encoding.UTF8.GetBytes(gotState), Encoding.UTF8.GetBytes(state))) {
                        await SendHtmlResponseAsync(tcp, 400, BuildHtmlPage(
                            L.P("로그인 확인에 실패했어요", "Sign-in verification failed"),
                            L.P("보안 확인 값이 맞지 않아요. 앨범 플레이어에서 다시 시도해 주세요.", "State verification failed. Please try again from Album Player."))).ConfigureAwait(false);
                        continue;
                    }
                    if (q.TryGetValue("error", out string? err) && !string.IsNullOrWhiteSpace(err)) {
                        string bodyMsg = err == "access_denied"
                            ? L.P("권한을 허용하지 않아 로그인을 멈췄어요. 이 창을 닫고 앨범 플레이어로 돌아가세요.", "Permission was not granted, so sign-in stopped. You can close this tab and return to Album Player.")
                            : L.P("로그인을 완료하지 못했어요. 이 창을 닫고 앨범 플레이어에서 다시 시도해 주세요.", "Could not complete sign-in. Close this tab and try again from Album Player.");
                        await SendHtmlResponseAsync(tcp, 200, BuildHtmlPage(L.P("로그인을 멈췄어요", "Sign-in cancelled"), bodyMsg)).ConfigureAwait(false);
                        callback = ("", "", err);
                        break;
                    }
                    q.TryGetValue("code", out string? gotCode);
                    q.TryGetValue("client_id", out string? gotClient);
                    if (string.IsNullOrWhiteSpace(gotCode)) {
                        await SendHtmlResponseAsync(tcp, 400, BuildHtmlPage(
                            L.P("로그인하지 못했어요", "Sign-in failed"),
                            L.P("인증 코드를 받지 못했어요. 앨범 플레이어에서 다시 시도해 주세요.", "No authorization code was returned. Please try again from Album Player."))).ConfigureAwait(false);
                        callback = ("", "", "missing_code");
                        break;
                    }
                    await SendHtmlResponseAsync(tcp, 200, BuildHtmlPage(
                        L.P("로그인 완료!", "Sign-in complete!"),
                        L.P("앨범 플레이어로 돌아가세요. 이 브라우저 탭은 닫아도 돼요.", "You can return to Album Player and close this browser tab."))).ConfigureAwait(false);
                    callback = (gotCode, gotClient ?? "", "");
                }
            }

            if (!string.IsNullOrEmpty(callback.Value.Error)) {
                string err = callback.Value.Error;
                return new ChatGptLoginResult(false, false, "", err == "access_denied"
                    ? L.P("ChatGPT 권한을 허용하지 않아 로그인을 멈췄어요.", "ChatGPT sign-in was cancelled because permission was not granted.")
                    : L.PF("ChatGPT 로그인을 마치지 못했어요 ({0}).", "Could not finish ChatGPT sign-in ({0}).", err));
            }
            code = callback.Value.Code;
            cbClient = callback.Value.CbClient;
        } finally {
            StopListener(listener);
        }

        string finalClientId;
        if (isNew) {
            if (string.IsNullOrWhiteSpace(cbClient) || string.Equals(cbClient, DynamicClientId, StringComparison.Ordinal)) {
                return new ChatGptLoginResult(false, false, "", L.P(
                    "ChatGPT 앱 등록이 완료되지 않았어요. 다시 로그인해 주세요.",
                    "ChatGPT app registration did not complete. Please sign in again."));
            }
            finalClientId = cbClient;
        } else {
            if (!string.IsNullOrWhiteSpace(cbClient) && !string.Equals(cbClient, clientId, StringComparison.Ordinal)) {
                return new ChatGptLoginResult(false, false, "", L.P(
                    "다른 앱 번호가 돌아와 로그인을 멈췄어요. 다시 시도해 주세요.",
                    "Client ID mismatch during sign-in. Please try again."));
            }
            finalClientId = clientId;
        }

        // Exchange authorization code for tokens (1 retry on 5xx or network error)
        var tokenForm = new List<(string K, string V)> {
            ("grant_type", "authorization_code"),
            ("client_id", finalClientId),
            ("code", code),
            ("code_verifier", verifier),
            ("redirect_uri", redirectUri),
            ("resource", Resource),
        };

        (HttpStatusCode Status, string Body)? tokenResp = null;
        string? netErr = null;
        for (int attempt = 0; attempt < 2; attempt++) {
            try {
                var r = await PostFormAsync(TokenEndpoint, tokenForm, ct).ConfigureAwait(false);
                if ((int)r.Status >= 500 && attempt == 0) {
                    await Task.Delay(1500, ct).ConfigureAwait(false);
                    continue;
                }
                tokenResp = r;
                break;
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return new ChatGptLoginResult(false, false, "", L.P("ChatGPT 로그인을 취소했어요.", "Cancelled ChatGPT sign-in."));
            } catch (Exception ex) {
                ErrorLog.Quiet(ex);
                netErr = ex.Message;
                if (attempt == 0) {
                    try { await Task.Delay(1500, ct).ConfigureAwait(false); } catch { break; }
                }
            }
        }

        if (tokenResp == null) {
            return new ChatGptLoginResult(false, false, "", L.PF(
                "ChatGPT 로그인 토큰을 받지 못했어요 ({0}). 인터넷 연결을 확인한 뒤 다시 시도해 주세요.",
                "Could not receive ChatGPT sign-in token ({0}). Check your internet connection and try again.", netErr ?? "network"));
        }

        if ((int)tokenResp.Value.Status is < 200 or > 299) {
            var (ec, desc) = ParseOAuthError(tokenResp.Value.Body);
            if (ec == "invalid_grant") {
                return new ChatGptLoginResult(false, false, "", L.P(
                    "로그인 코드가 만료됐어요. [ChatGPT로 로그인]을 다시 눌러 주세요.",
                    "The sign-in code expired. Please click [Sign in with ChatGPT] again."));
            }
            string detail = string.IsNullOrWhiteSpace(desc) ? ec : $"{ec}: {desc}".Trim(':', ' ');
            return new ChatGptLoginResult(false, false, "", L.PF(
                "ChatGPT 로그인을 마치지 못했어요 (HTTP {0}{1}).",
                "Could not complete ChatGPT sign-in (HTTP {0}{1}).",
                (int)tokenResp.Value.Status,
                detail.Length > 0 ? ", " + detail : ""));
        }

        string accessToken, refreshToken, idToken, tokenType, scopeStr;
        long expiresIn;
        try {
            using var doc = JsonDocument.Parse(tokenResp.Value.Body);
            var root = doc.RootElement;
            accessToken = GetString(root, "access_token");
            refreshToken = GetString(root, "refresh_token");
            idToken = GetString(root, "id_token");
            tokenType = GetString(root, "token_type");
            if (tokenType.Length == 0) tokenType = "Bearer";
            scopeStr = GetString(root, "scope");
            expiresIn = GetInt64(root, "expires_in", 3600);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return new ChatGptLoginResult(false, false, "", L.P(
                "ChatGPT 로그인 응답을 읽지 못했어요. 다시 시도해 주세요.",
                "Could not parse the ChatGPT sign-in response. Please try again."));
        }

        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(idToken)) {
            return new ChatGptLoginResult(false, false, "", L.P(
                "ChatGPT 로그인 응답에 필요한 토큰이 빠졌어요. 다시 로그인해 주세요.",
                "The ChatGPT sign-in response was missing required tokens. Please sign in again."));
        }

        // Verify ID token signature (JWKS RS256), iss, aud, exp, nonce, sub
        (string Sub, string Email) verified;
        try {
            verified = await VerifyIdTokenAsync(idToken, finalClientId, nonce, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return new ChatGptLoginResult(false, false, "", L.PF(
                "ChatGPT 계정 검증에 실패했어요 ({0}). 다시 로그인해 주세요.",
                "ChatGPT account verification failed ({0}). Please sign in again.", ex.Message));
        }

        if (!isNew && oldSub.Length > 0 && !string.Equals(verified.Sub, oldSub, StringComparison.Ordinal)) {
            return new ChatGptLoginResult(false, false, "", L.P(
                "이전에 연결한 ChatGPT 계정과 달라요. 다른 계정은 [다른 계정으로 로그인]을 눌러 주세요.",
                "This is a different ChatGPT account from the one previously connected. Use [Sign in with another account] to switch."));
        }

        var scopes = scopeStr.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var newReg = new Registration {
            ClientId = finalClientId,
            Email = verified.Email,
            Issuer = Issuer,
            Subject = verified.Sub,
            ExtAgentHostId = hostId,
            IdToken = idToken,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            TokenType = tokenType,
            ExpiresIn = expiresIn,
            ExpiresAtMs = nowMs + expiresIn * 1000L,
            Scopes = scopes,
            SavedAtMs = nowMs,
        };

        if (!SaveRegistration(paths, newReg, makeActive: true)) {
            return new ChatGptLoginResult(false, false, "", L.P(
                "로그인 토큰을 암호화해 저장하지 못했어요. 폴더 권한이나 Windows 계정 상태를 확인해 주세요.",
                "Could not encrypt and save the sign-in token locally. Check folder permissions or your Windows account status."));
        }

        bool planReady = scopes.Any(s => string.Equals(s, PlanScope, StringComparison.Ordinal));
        string msg = planReady
            ? L.P("ChatGPT 구독 계정으로 로그인했어요.", "Signed in with your ChatGPT subscription.")
            : L.P("로그인했지만 ChatGPT 요금제 사용 권한이 허용되지 않았어요. [요금제 권한 다시 받기]를 눌러 주세요.",
                  "Signed in, but direct ChatGPT plan usage permission was not granted. Click [Grant plan permission] to try again.");
        return new ChatGptLoginResult(true, planReady, verified.Email, msg);
    }

    /// <summary>Returns a valid access token, refreshing automatically when within 5 minutes of expiry.</summary>
    public static async Task<string> GetAccessTokenAsync(AppPaths? paths, CancellationToken ct = default) {
        if (paths == null) return "";
        var reg = LoadActive(paths);
        if (reg == null || string.IsNullOrWhiteSpace(reg.RefreshToken)) return "";
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!string.IsNullOrWhiteSpace(reg.AccessToken) && reg.ExpiresAtMs - nowMs > 300_000)
            return reg.AccessToken;
        if (await RefreshNowAsync(paths, ct).ConfigureAwait(false))
            return LoadActive(paths)?.AccessToken ?? "";
        return "";
    }

    /// <summary>Refreshes the active OAuth access token using refresh_token (serialized via SemaphoreSlim).</summary>
    public static async Task<bool> RefreshNowAsync(AppPaths? paths, CancellationToken ct = default) {
        if (paths == null) return false;
        await RefreshGate.WaitAsync(ct).ConfigureAwait(false);
        try {
            var reg = LoadActive(paths);
            if (reg == null || string.IsNullOrWhiteSpace(reg.RefreshToken)) return false;
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!string.IsNullOrWhiteSpace(reg.AccessToken) && reg.ExpiresAtMs - nowMs > 3_000_000)
                return true; // Another call just refreshed it.

            var form = new List<(string K, string V)> {
                ("grant_type", "refresh_token"),
                ("client_id", reg.ClientId),
                ("refresh_token", reg.RefreshToken),
                ("resource", Resource),
            };

            (HttpStatusCode Status, string Body)? resp = null;
            for (int attempt = 0; attempt < 2; attempt++) {
                try {
                    var r = await PostFormAsync(TokenEndpoint, form, ct).ConfigureAwait(false);
                    if ((int)r.Status >= 500 && attempt == 0) {
                        await Task.Delay(1500, ct).ConfigureAwait(false);
                        continue;
                    }
                    resp = r;
                    break;
                } catch (OperationCanceledException) {
                    return false;
                } catch (Exception ex) {
                    ErrorLog.Quiet(ex);
                    if (attempt == 0) {
                        try { await Task.Delay(1500, ct).ConfigureAwait(false); } catch { return false; }
                    } else {
                        return false;
                    }
                }
            }

            if (resp == null) return false;
            if ((int)resp.Value.Status is >= 200 and <= 299) {
                try {
                    using var doc = JsonDocument.Parse(resp.Value.Body);
                    var root = doc.RootElement;
                    string at = GetString(root, "access_token");
                    if (string.IsNullOrWhiteSpace(at)) return false;
                    long expIn = GetInt64(root, "expires_in", 3600);
                    long now2 = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    reg.AccessToken = at;
                    reg.ExpiresIn = expIn;
                    reg.ExpiresAtMs = now2 + expIn * 1000L;
                    reg.SavedAtMs = now2;
                    string rt2 = GetString(root, "refresh_token");
                    if (rt2.Length > 0) reg.RefreshToken = rt2;
                    string idt2 = GetString(root, "id_token");
                    if (idt2.Length > 0) reg.IdToken = idt2;
                    string sc2 = GetString(root, "scope");
                    if (sc2.Length > 0) reg.Scopes = sc2.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                    SaveRegistration(paths, reg, makeActive: false);
                    return true;
                } catch (Exception ex) {
                    ErrorLog.Quiet(ex);
                    return false;
                }
            }

            var (ec, _) = ParseOAuthError(resp.Value.Body);
            if (ec is "invalid_grant" or "invalid_refresh_token" or "token_expired"
                or "refresh_token_expired" or "refresh_token_invalidated" or "refresh_token_reused") {
                ClearActiveTokens(paths, reg.ClientId);
            }
            return false;
        } finally {
            RefreshGate.Release();
        }
    }

    /// <summary>Revokes the refresh token at OpenAI's revocation endpoint (best effort) and clears local tokens.</summary>
    public static async Task<bool> SignOutAsync(AppPaths? paths, CancellationToken ct = default) {
        if (paths == null) return true;
        CancelPendingLogin();
        var reg = LoadActive(paths);
        if (reg == null) return true;
        string rt = reg.RefreshToken;
        string cid = reg.ClientId;
        bool confirmed = string.IsNullOrWhiteSpace(rt);
        if (!confirmed) {
            try {
                var disc = await GetDiscoveryAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(disc.RevocationEndpoint)) {
                    for (int attempt = 0; attempt < 2; attempt++) {
                        try {
                            var r = await PostFormAsync(disc.RevocationEndpoint, [
                                ("token", rt),
                                ("token_type_hint", "refresh_token"),
                                ("client_id", cid),
                            ], ct).ConfigureAwait(false);
                            if (r.Status == HttpStatusCode.OK) { confirmed = true; break; }
                            if ((int)r.Status < 500) break;
                        } catch (Exception ex) {
                            ErrorLog.Quiet(ex);
                        }
                        try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch { break; }
                    }
                }
            } catch (Exception ex) {
                ErrorLog.Quiet(ex);
            }
        }
        ClearActiveTokens(paths, cid);
        return confirmed;
    }

    // ───────── ID Token JWKS Verification ─────────

    static async Task<DiscoveryDoc> GetDiscoveryAsync(CancellationToken ct) {
        lock (DiscoveryGate) {
            if (cachedDiscovery != null) return cachedDiscovery;
        }
        var (status, body) = await GetJsonAsync(DiscoveryEndpoint, null, ct).ConfigureAwait(false);
        if ((int)status is < 200 or > 299)
            throw new InvalidOperationException("OpenAI discovery failed");
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var parsed = new DiscoveryDoc {
            Issuer = GetString(root, "issuer") is { Length: > 0 } iss ? iss : Issuer,
            JwksUri = GetString(root, "jwks_uri"),
            RevocationEndpoint = GetString(root, "revocation_endpoint"),
        };
        lock (DiscoveryGate) cachedDiscovery = parsed;
        return parsed;
    }

    static async Task<(string Sub, string Email)> VerifyIdTokenAsync(string jwt, string clientId, string expectedNonce, CancellationToken ct) {
        string[] parts = jwt.Split('.');
        if (parts.Length != 3) throw new InvalidOperationException("invalid JWT format");

        string headerJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[0]));
        string payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
        byte[] sigBytes = Base64UrlDecode(parts[2]);
        byte[] signingInput = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);

        string alg, kid;
        using (var hDoc = JsonDocument.Parse(headerJson)) {
            alg = GetString(hDoc.RootElement, "alg");
            kid = GetString(hDoc.RootElement, "kid");
        }
        if (!string.Equals(alg, "RS256", StringComparison.Ordinal))
            throw new InvalidOperationException("unsupported JWT alg");

        var disc = await GetDiscoveryAsync(ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(disc.JwksUri))
            throw new InvalidOperationException("missing jwks_uri");

        var (jwksStatus, jwksBody) = await GetJsonAsync(disc.JwksUri, null, ct).ConfigureAwait(false);
        if ((int)jwksStatus is < 200 or > 299)
            throw new InvalidOperationException("JWKS fetch failed");

        bool sigOk = false;
        using (var jwksDoc = JsonDocument.Parse(jwksBody)) {
            if (jwksDoc.RootElement.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Array) {
                foreach (var k in keys.EnumerateArray()) {
                    if (k.ValueKind != JsonValueKind.Object) continue;
                    if (!string.Equals(GetString(k, "kty"), "RSA", StringComparison.Ordinal)) continue;
                    string kKid = GetString(k, "kid");
                    if (kid.Length > 0 && kKid.Length > 0 && !string.Equals(kKid, kid, StringComparison.Ordinal)) continue;
                    string nStr = GetString(k, "n");
                    string eStr = GetString(k, "e");
                    if (nStr.Length == 0 || eStr.Length == 0) continue;
                    try {
                        using var rsa = RSA.Create();
                        rsa.ImportParameters(new RSAParameters {
                            Modulus = Base64UrlDecode(nStr),
                            Exponent = Base64UrlDecode(eStr),
                        });
                        if (rsa.VerifyData(signingInput, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) {
                            sigOk = true;
                            break;
                        }
                    } catch {
                        // Try next key
                    }
                }
            }
        }
        if (!sigOk) throw new InvalidOperationException("JWT signature invalid");

        using var pDoc = JsonDocument.Parse(payloadJson);
        var claims = pDoc.RootElement;
        string iss = GetString(claims, "iss");
        if (!string.Equals(iss, disc.Issuer, StringComparison.Ordinal))
            throw new InvalidOperationException("issuer mismatch");

        bool audOk = false;
        if (claims.TryGetProperty("aud", out var audEl)) {
            if (audEl.ValueKind == JsonValueKind.String)
                audOk = string.Equals(audEl.GetString(), clientId, StringComparison.Ordinal);
            else if (audEl.ValueKind == JsonValueKind.Array) {
                foreach (var item in audEl.EnumerateArray()) {
                    if (item.ValueKind == JsonValueKind.String && string.Equals(item.GetString(), clientId, StringComparison.Ordinal)) {
                        audOk = true;
                        break;
                    }
                }
            }
        }
        if (!audOk) throw new InvalidOperationException("audience mismatch");

        long expSec = GetInt64(claims, "exp", 0);
        long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (expSec + 60 < nowSec) throw new InvalidOperationException("token expired");

        string nonce = GetString(claims, "nonce");
        if (!string.Equals(nonce, expectedNonce, StringComparison.Ordinal))
            throw new InvalidOperationException("nonce mismatch");

        string sub = GetString(claims, "sub");
        if (string.IsNullOrWhiteSpace(sub))
            throw new InvalidOperationException("missing subject");

        string email = GetString(claims, "email");
        return (sub, email);
    }

    // ───────── Local DPAPI Storage ─────────

    static Registration? LoadActive(AppPaths? paths) {
        if (paths == null) return null;
        lock (StoreGate) {
            var state = LoadStateUnlocked(paths);
            if (string.IsNullOrWhiteSpace(state.ActiveClientId)) return null;
            return state.Regs.TryGetValue(state.ActiveClientId, out var reg) ? reg : null;
        }
    }

    static StoreState LoadStateUnlocked(AppPaths paths) {
        var state = new StoreState();
        string raw = AiSecretStore.LoadKey(paths.ChatGptOAuthFile);
        if (string.IsNullOrWhiteSpace(raw)) return state;
        try {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            state.ActiveClientId = GetString(root, "active");
            if (root.TryGetProperty("regs", out var regs) && regs.ValueKind == JsonValueKind.Object) {
                foreach (var prop in regs.EnumerateObject()) {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    var o = prop.Value;
                    var r = new Registration {
                        ClientId = GetString(o, "client_id") is { Length: > 0 } c ? c : prop.Name,
                        Email = GetString(o, "email"),
                        Issuer = GetString(o, "issuer"),
                        Subject = GetString(o, "subject"),
                        ExtAgentHostId = GetString(o, "ext_agent_host_id"),
                        IdToken = GetString(o, "id_token"),
                        AccessToken = GetString(o, "access_token"),
                        RefreshToken = GetString(o, "refresh_token"),
                        TokenType = GetString(o, "token_type"),
                        ExpiresIn = GetInt64(o, "expires_in", 3600),
                        ExpiresAtMs = GetInt64(o, "expires_at", 0),
                        SavedAtMs = GetInt64(o, "saved_at", 0),
                    };
                    if (o.TryGetProperty("scopes", out var scArr) && scArr.ValueKind == JsonValueKind.Array) {
                        foreach (var item in scArr.EnumerateArray()) {
                            if (item.ValueKind == JsonValueKind.String) {
                                string s = item.GetString() ?? "";
                                if (s.Length > 0) r.Scopes.Add(s);
                            }
                        }
                    }
                    state.Regs[r.ClientId] = r;
                }
            }
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
        }
        return state;
    }

    static bool SaveRegistration(AppPaths paths, Registration reg, bool makeActive) {
        lock (StoreGate) {
            var state = LoadStateUnlocked(paths);
            state.Regs[reg.ClientId] = reg;
            if (makeActive) state.ActiveClientId = reg.ClientId;
            return SaveStateUnlocked(paths, state);
        }
    }

    static void ClearActiveTokens(AppPaths paths, string clientId) {
        lock (StoreGate) {
            var state = LoadStateUnlocked(paths);
            if (state.Regs.TryGetValue(clientId, out var r)) {
                r.AccessToken = "";
                r.RefreshToken = "";
                r.IdToken = "";
                r.ExpiresAtMs = 0;
                r.Scopes.Clear();
            }
            SaveStateUnlocked(paths, state);
        }
    }

    static bool SaveStateUnlocked(AppPaths paths, StoreState state) {
        var buffer = new ArrayBufferWriter<byte>(2048);
        using (var w = new Utf8JsonWriter(buffer)) {
            w.WriteStartObject();
            w.WriteString("active", state.ActiveClientId);
            w.WritePropertyName("regs");
            w.WriteStartObject();
            foreach (var kv in state.Regs) {
                var r = kv.Value;
                w.WritePropertyName(kv.Key);
                w.WriteStartObject();
                w.WriteString("client_id", r.ClientId);
                w.WriteString("email", r.Email);
                w.WriteString("issuer", r.Issuer);
                w.WriteString("subject", r.Subject);
                w.WriteString("ext_agent_host_id", r.ExtAgentHostId);
                if (r.IdToken.Length > 0) w.WriteString("id_token", r.IdToken);
                if (r.AccessToken.Length > 0) w.WriteString("access_token", r.AccessToken);
                if (r.RefreshToken.Length > 0) w.WriteString("refresh_token", r.RefreshToken);
                w.WriteString("token_type", r.TokenType);
                w.WriteNumber("expires_in", r.ExpiresIn);
                w.WriteNumber("expires_at", r.ExpiresAtMs);
                w.WriteNumber("saved_at", r.SavedAtMs);
                w.WritePropertyName("scopes");
                w.WriteStartArray();
                foreach (string s in r.Scopes) w.WriteStringValue(s);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        string json = Encoding.UTF8.GetString(buffer.WrittenSpan);
        return AiSecretStore.SaveKey(paths.ChatGptOAuthFile, json);
    }

    static bool IsValidHostId(string value) {
        if (value.StartsWith("urn:uuid:", StringComparison.Ordinal)) {
            return Guid.TryParseExact(value.AsSpan(9), "D", out _);
        }
        if (value.StartsWith("urn:ietf:params:oauth:jwk-thumbprint:", StringComparison.Ordinal)) {
            return value.Length > 37 && value.Length <= 128;
        }
        return false;
    }

    static string CreateHostId() => "urn:uuid:" + Guid.NewGuid().ToString("D");

    static string GetOrCreateHostId(AppPaths paths) {
        try {
            if (File.Exists(paths.ChatGptHostIdFile)) {
                string existing = File.ReadAllText(paths.ChatGptHostIdFile, Encoding.UTF8).Trim();
                if (IsValidHostId(existing)) return existing;
            }
            string id = CreateHostId();
            string? dir = Path.GetDirectoryName(paths.ChatGptHostIdFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(paths.ChatGptHostIdFile, id, Encoding.UTF8);
            return id;
        } catch (Exception ex) {
            ErrorLog.Quiet(ex);
            return CreateHostId();
        }
    }

    // ───────── Local HTTP Callback Helpers ─────────

    static void StopListener(TcpListener listener) {
        try { listener.Stop(); } catch { }
        lock (StoreGate) {
            if (ReferenceEquals(activeListener, listener)) activeListener = null;
        }
    }

    static async Task<Dictionary<string, string>?> ReadCallbackQueryAsync(TcpClient tcp, CancellationToken ct) {
        try {
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(TimeSpan.FromSeconds(10));
            var stream = tcp.GetStream();
            var buf = new byte[16384];
            int total = 0;
            while (total < buf.Length) {
                int n = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total), readCts.Token).ConfigureAwait(false);
                if (n <= 0) break;
                total += n;
                string head = Encoding.ASCII.GetString(buf, 0, total);
                if (head.Contains("\r\n\r\n", StringComparison.Ordinal) || head.Contains("\n\n", StringComparison.Ordinal))
                    break;
            }
            if (total == 0) return null;
            string text = Encoding.ASCII.GetString(buf, 0, total);
            int nl = text.IndexOfAny(['\r', '\n']);
            string firstLine = nl >= 0 ? text[..nl] : text;
            string[] parts = firstLine.Split(' ');
            if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.Ordinal)) return null;
            string target = parts[1];
            int qIdx = target.IndexOf('?');
            string path = qIdx >= 0 ? target[..qIdx] : target;
            if (!string.Equals(path, CallbackPath, StringComparison.Ordinal)) return null;

            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (qIdx >= 0 && qIdx + 1 < target.Length) {
                string qs = target[(qIdx + 1)..];
                foreach (string pair in qs.Split('&', StringSplitOptions.RemoveEmptyEntries)) {
                    int eq = pair.IndexOf('=');
                    string k = Uri.UnescapeDataString((eq >= 0 ? pair[..eq] : pair).Replace('+', ' '));
                    string v = eq >= 0 ? Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' ')) : "";
                    dict[k] = v;
                }
            }
            return dict;
        } catch {
            return null;
        }
    }

    static string BuildHtmlPage(string title, string message) {
        string escTitle = WebUtility.HtmlEncode(title);
        string escMsg = WebUtility.HtmlEncode(message);
        return "<!doctype html><html lang=\"ko\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
               $"<title>Album Player — {escTitle}</title>" +
               "<style>body{font-family:'Segoe UI',system-ui,sans-serif;background:#f7f7f8;color:#1d1d1f;margin:0;padding:48px 24px;display:flex;justify-content:center;}" +
               ".card{max-width:460px;background:#fff;border-radius:14px;padding:28px 32px;box-shadow:0 4px 20px rgba(0,0,0,.08);}" +
               "h2{margin:0 0 12px;font-size:20px;}p{margin:0;font-size:15px;line-height:1.6;color:#444;}</style>" +
               $"</head><body><div class=\"card\"><h2>{escTitle}</h2><p>{escMsg}</p></div></body></html>";
    }

    static async Task SendHtmlResponseAsync(TcpClient tcp, int statusCode, string html) {
        try {
            byte[] body = Encoding.UTF8.GetBytes(html);
            string reason = statusCode == 200 ? "OK" : statusCode == 400 ? "Bad Request" : "Not Found";
            string header = $"HTTP/1.1 {statusCode} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            byte[] headBytes = Encoding.ASCII.GetBytes(header);
            var stream = tcp.GetStream();
            await stream.WriteAsync(headBytes).ConfigureAwait(false);
            await stream.WriteAsync(body).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);
        } catch { }
    }

    // ───────── HTTP & Encoding Helpers ─────────

    static async Task<(HttpStatusCode Status, string Body)> PostFormAsync(string url, List<(string K, string V)> form, CancellationToken ct) {
        using var handler = new HttpClientHandler { UseCookies = false, AllowAutoRedirect = true };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(EncodeForm(form), Encoding.UTF8, "application/x-www-form-urlencoded");
        using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (resp.StatusCode, body);
    }

    static async Task<(HttpStatusCode Status, string Body)> GetJsonAsync(string url, string? bearer, CancellationToken ct) {
        using var handler = new HttpClientHandler { UseCookies = false, AllowAutoRedirect = true };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(bearer))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (resp.StatusCode, body);
    }

    static string EncodeForm(List<(string K, string V)> form) {
        var sb = new StringBuilder(256);
        for (int i = 0; i < form.Count; i++) {
            if (i > 0) sb.Append('&');
            sb.Append(Uri.EscapeDataString(form[i].K));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(form[i].V));
        }
        return sb.ToString();
    }

    static (string Code, string Desc) ParseOAuthError(string body) {
        if (string.IsNullOrWhiteSpace(body)) return ("", "");
        try {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string ec = "";
            if (root.TryGetProperty("error", out var errEl)) {
                if (errEl.ValueKind == JsonValueKind.String) ec = errEl.GetString() ?? "";
                else if (errEl.ValueKind == JsonValueKind.Object) {
                    ec = GetString(errEl, "code");
                    if (ec.Length == 0) ec = GetString(errEl, "type");
                }
            }
            if (ec.Length == 0) ec = GetString(root, "code");
            string desc = GetString(root, "error_description");
            if (desc.Length == 0 && root.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object)
                desc = GetString(errObj, "message");
            if (desc.Length > 160) desc = desc[..160] + "…";
            return (ec, desc);
        } catch {
            return ("", "");
        }
    }

    static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] Base64UrlDecode(string s) {
        string b = s.Replace('-', '+').Replace('_', '/');
        int mod = b.Length % 4;
        if (mod == 2) b += "==";
        else if (mod == 3) b += "=";
        return Convert.FromBase64String(b);
    }

    static string GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? (prop.GetString() ?? "") : "";

    static long GetInt64(JsonElement el, string name, long fallback) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long v) ? v : fallback;
}
