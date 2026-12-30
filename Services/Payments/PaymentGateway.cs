using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EventBookingManagementSystem.Services.Payments
{
    /* --------------------------------- contracts -------------------------------- */

    public record RefundGatewayRequest(
        int BookingId,
        string Channel,            // bkash | nagad | rocket | card | cash | bank
        string? Account,           // wallet number / masked card / bank account
        decimal Amount,
        string Reason,
        string? OriginalGatewayPaymentId,
        string? OriginalGatewayTrxId);

    public record GatewayResult(
        bool Success,
        string? GatewayName,
        string? GatewayRef,
        string Status,
        string Message,
        string? Raw = null)
    {
        public static GatewayResult Ok(string gateway, string reference, string message, string? raw = null)
            => new(true, gateway, reference, "Completed", message, raw);

        public static GatewayResult Fail(string gateway, string message, string? raw = null)
            => new(false, gateway, null, "Failed", message, raw);
    }

    public record GatewayStatus(
        string ActiveGateway,
        bool LiveConfigured,
        bool Reachable,
        string? Message,
        string Mode);

    public interface IPaymentGateway
    {
        string Name { get; }

        /// <summary>True when the gateway performs real network calls.</summary>
        bool IsLive { get; }

        Task<GatewayResult> RefundAsync(RefundGatewayRequest request, CancellationToken cancellationToken = default);

        Task<GatewayStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    }

    /* ----------------------------------- mock ---------------------------------- */

    /// <summary>
    /// Default gateway. Simulates a Bangladeshi mobile-wallet refund without touching the
    /// network so the whole platform works offline, on any machine, with no credentials.
    /// References are shaped like real bKash/Nagad refund ids so the UI and reports look
    /// exactly like a production run.
    /// </summary>
    public class MockPaymentGateway : IPaymentGateway
    {
        public string Name => "mock-sandbox";

        public bool IsLive => false;

        public Task<GatewayResult> RefundAsync(RefundGatewayRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Amount <= 0)
                return Task.FromResult(GatewayResult.Fail(Name, "Refund amount must be greater than zero."));

            if (string.IsNullOrWhiteSpace(request.Account) &&
                request.Channel is not ("cash"))
                return Task.FromResult(GatewayResult.Fail(Name,
                    $"A {request.Channel} refund needs a destination account (wallet number / card / bank account)."));

            var prefix = request.Channel switch
            {
                "bkash" => "BKS",
                "nagad" => "NGD",
                "rocket" => "RKT",
                "card" => "CRD",
                "bank" => "BNK",
                _ => "CSH"
            };

            var reference = $"{prefix}-RFD-{Guid.NewGuid().ToString("N")[..10].ToUpperInvariant()}";

            var raw = JsonSerializer.Serialize(new
            {
                gateway = "mock-sandbox",
                channel = request.Channel,
                to = request.Account,
                amount = request.Amount,
                reference,
                statusCode = "0000",
                statusMessage = "Successful (simulated)"
            });

            return Task.FromResult(GatewayResult.Ok(Name, reference,
                $"Simulated {request.Channel} refund of {request.Amount:N2} BDT to {request.Account}.", raw));
        }

        public Task<GatewayStatus> GetStatusAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new GatewayStatus(Name, false, true,
                "Simulated gateway — no network calls, works offline.", "sandbox-simulated"));
    }

    /* ------------------------------- bKash sandbox ------------------------------ */

    /// <summary>
    /// Real bKash Tokenized Checkout (v1.2.0-beta) sandbox integration.
    /// Grant token -> call payment/refund with the ORIGINAL paymentID + trxID.
    ///
    /// bKash can only refund a transaction it actually processed, so a real API call is made
    /// only when the booking carries a genuine bKash payment id/trx id. Otherwise the class
    /// reports that clearly instead of faking a success.
    /// </summary>
    public class BkashSandboxGateway : IPaymentGateway
    {
        private readonly HttpClient _http;
        private readonly IConfiguration _configuration;
        private readonly ILogger<BkashSandboxGateway> _logger;

        private string? _token;
        private DateTime _tokenExpiresAt = DateTime.MinValue;

        public BkashSandboxGateway(HttpClient http, IConfiguration configuration, ILogger<BkashSandboxGateway> logger)
        {
            _http = http;
            _configuration = configuration;
            _logger = logger;
        }

        public string Name => "bkash-sandbox";

        public bool IsLive => true;

        private string BaseUrl =>
            _configuration["Payments:Bkash:BaseUrl"]?.TrimEnd('/')
            ?? "https://tokenized.sandbox.bka.sh/v1.2.0-beta";

        private string Username => _configuration["Payments:Bkash:Username"] ?? "";
        private string Password => _configuration["Payments:Bkash:Password"] ?? "";
        private string AppKey => _configuration["Payments:Bkash:AppKey"] ?? "";
        private string AppSecret => _configuration["Payments:Bkash:AppSecret"] ?? "";

        private bool Configured =>
            !string.IsNullOrWhiteSpace(Username) &&
            !string.IsNullOrWhiteSpace(Password) &&
            !string.IsNullOrWhiteSpace(AppKey) &&
            !string.IsNullOrWhiteSpace(AppSecret);

        public async Task<GatewayResult> RefundAsync(RefundGatewayRequest request,
            CancellationToken cancellationToken = default)
        {
            if (!Configured)
                return GatewayResult.Fail(Name, "bKash sandbox credentials are not configured (Payments:Bkash:*).");

            if (string.IsNullOrWhiteSpace(request.OriginalGatewayTrxId) ||
                string.IsNullOrWhiteSpace(request.OriginalGatewayPaymentId))
            {
                return GatewayResult.Fail(Name,
                    "This booking was not paid through the bKash gateway, so bKash cannot refund it. " +
                    "Use the original payment method instead.");
            }

            var token = await GetTokenAsync(cancellationToken);
            if (token is null)
                return GatewayResult.Fail(Name, "Could not obtain a token from the bKash sandbox.");

            var body = new JsonObject
            {
                ["paymentID"] = request.OriginalGatewayPaymentId,
                ["amount"] = request.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                ["trxID"] = request.OriginalGatewayTrxId,
                ["sku"] = $"EBMS-{request.BookingId}",
                ["reason"] = string.IsNullOrWhiteSpace(request.Reason) ? "Customer refund" : request.Reason
            };

            using var message = new HttpRequestMessage(HttpMethod.Post,
                $"{BaseUrl}/tokenized/checkout/payment/refund");
            ApplyHeaders(message, token);
            message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            try
            {
                using var response = await _http.SendAsync(message, cancellationToken);
                var raw = await response.Content.ReadAsStringAsync(cancellationToken);
                var json = Parse(raw);

                var statusCode = json?["statusCode"]?.GetValue<string>();
                var refundRef = json?["refundTrxID"]?.GetValue<string>()
                                ?? json?["trxID"]?.GetValue<string>();

                if (statusCode == "0000" && !string.IsNullOrWhiteSpace(refundRef))
                {
                    return GatewayResult.Ok(Name, refundRef,
                        json?["statusMessage"]?.GetValue<string>() ?? "Refund successful.", raw);
                }

                return GatewayResult.Fail(Name,
                    json?["statusMessage"]?.GetValue<string>() ?? $"bKash refund failed (HTTP {(int)response.StatusCode}).",
                    raw);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "bKash sandbox refund call failed for booking {BookingId}.", request.BookingId);
                return GatewayResult.Fail(Name, $"bKash sandbox unreachable: {ex.Message}");
            }
        }

        public async Task<GatewayStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            if (!Configured)
                return new GatewayStatus(Name, false, false,
                    "bKash sandbox credentials are not configured. Add Payments:Bkash:* to appsettings or environment variables.",
                    "sandbox-live");

            var token = await GetTokenAsync(cancellationToken);
            return token is null
                ? new GatewayStatus(Name, true, false, "Credentials are set but the bKash sandbox token grant failed.",
                    "sandbox-live")
                : new GatewayStatus(Name, true, true, "Connected to the bKash sandbox (token granted).",
                    "sandbox-live");
        }

        private async Task<string?> GetTokenAsync(CancellationToken cancellationToken)
        {
            if (!string.IsNullOrEmpty(_token) && DateTime.UtcNow < _tokenExpiresAt)
                return _token;

            var body = new JsonObject
            {
                ["app_key"] = AppKey,
                ["app_secret"] = AppSecret
            };

            using var message = new HttpRequestMessage(HttpMethod.Post,
                $"{BaseUrl}/tokenized/checkout/token/grant");
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.TryAddWithoutValidation("username", Username);
            message.Headers.TryAddWithoutValidation("password", Password);
            message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            try
            {
                using var response = await _http.SendAsync(message, cancellationToken);
                var raw = await response.Content.ReadAsStringAsync(cancellationToken);
                var json = Parse(raw);

                var token = json?["id_token"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(token)) return null;

                var expiresIn = json?["expires_in"]?.GetValue<int>() ?? 3600;
                _token = token;
                // Refresh a little early so a long batch of refunds never uses a stale token.
                _tokenExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 120));
                return _token;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "bKash sandbox token grant failed.");
                return null;
            }
        }

        private void ApplyHeaders(HttpRequestMessage message, string token)
        {
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.TryAddWithoutValidation("username", Username);
            message.Headers.TryAddWithoutValidation("password", Password);
            message.Headers.TryAddWithoutValidation("Authorization", token);
            message.Headers.TryAddWithoutValidation("X-APP-Key", AppKey);
        }

        private static JsonNode? Parse(string raw)
        {
            try { return JsonNode.Parse(raw); }
            catch { return null; }
        }
    }

    /* --------------------------------- resolver -------------------------------- */

    /// <summary>
    /// Chooses the active gateway from configuration (Payments:Gateway).
    /// "bkash-sandbox" uses the real sandbox; anything else uses the offline simulator.
    /// </summary>
    public class PaymentGatewayResolver
    {
        private readonly MockPaymentGateway _mock;
        private readonly BkashSandboxGateway _bkash;
        private readonly IConfiguration _configuration;

        public PaymentGatewayResolver(MockPaymentGateway mock, BkashSandboxGateway bkash, IConfiguration configuration)
        {
            _mock = mock;
            _bkash = bkash;
            _configuration = configuration;
        }

        public string ConfiguredName =>
            (_configuration["Payments:Gateway"] ?? "mock").Trim().ToLowerInvariant();

        public IPaymentGateway Active => ConfiguredName switch
        {
            "bkash" or "bkash-sandbox" => _bkash,
            _ => _mock
        };

        public IPaymentGateway All => Active;

        public async Task<List<GatewayStatus>> GetAllStatusAsync(CancellationToken cancellationToken = default)
        {
            var list = new List<GatewayStatus> { await _mock.GetStatusAsync(cancellationToken) };
            if (ConfiguredName is "bkash" or "bkash-sandbox")
                list.Add(await _bkash.GetStatusAsync(cancellationToken));
            else
                list.Add(new GatewayStatus("bkash-sandbox", false, false,
                    "Available but not active. Set Payments:Gateway to 'bkash-sandbox'.", "inactive"));
            return list;
        }
    }
}
