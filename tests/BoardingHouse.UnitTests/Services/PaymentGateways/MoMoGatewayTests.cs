using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.PaymentGateways;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Services.PaymentGateways.MoMo;

namespace BoardingHouse.UnitTests.Services.PaymentGateways;

public class MoMoGatewayTests
{
    private const string PartnerCode = "MOMOTEST";
    private const string AccessKey = "TESTACCESSKEY";
    private const string SecretKey = "TESTSECRETKEY0123456789";
    private const string OrderId = "6f1c0b9a2d4e4f7a9b3c1d2e3f405162";
    private const string RedirectUrl = "http://localhost:3000/tenant-portal/payments/momo-return";
    private const string IpnUrl = "https://api.test/api/payment-gateways/momo/ipn";
    private const string PayUrl = "https://test-payment.momo.vn/v2/gateway/pay?t=abc";
    private static readonly Guid PaymentId = Guid.Parse("6f1c0b9a-2d4e-4f7a-9b3c-1d2e3f405162");
    private static readonly Guid InvoiceId = Guid.Parse("3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f");

    private const string ExpectedCreateData =
        "accessKey=TESTACCESSKEY&amount=3000000&extraData=&ipnUrl=https://api.test/api/payment-gateways/momo/ipn"
        + "&orderId=6f1c0b9a2d4e4f7a9b3c1d2e3f405162&orderInfo=Invoice INV-202611-0001&partnerCode=MOMOTEST"
        + "&redirectUrl=http://localhost:3000/tenant-portal/payments/momo-return?invoiceId=3c9d2e7f-1a4b-4c5d-8e6f-7a8b9c0d1e2f"
        + "&requestId=6f1c0b9a2d4e4f7a9b3c1d2e3f405162&requestType=captureWallet";

    private const string ExpectedCreateSignature = "8739c293dd08ee175e4c8c8560e55eddc56ccc143ccf8d4b2543322069579e41";
    private const string ExpectedIpnSignature = "94a4747b489c7659b099b580d24b18cfd474a5f3ece67e96bfa2af09c6526e03";

    private static readonly string[] NumericFields = ["amount", "resultCode", "transId", "responseTime"];
    private static readonly GatewayCredentials Credentials = new(PartnerCode, SecretKey, AccessKey);

    private readonly StubHandler _handler = new();
    private readonly MoMoGateway _gateway;

    public MoMoGatewayTests()
    {
        // Explicit, not the default: ExpectedCreateData / ExpectedCreateSignature were computed for captureWallet
        _gateway = new MoMoGateway(new HttpClient(_handler), Options.Create(new MoMoOptions
        {
            BaseUrl = "https://test-payment.momo.vn",
            RedirectUrl = RedirectUrl,
            IpnUrl = IpnUrl,
            Lang = "vi",
            RequestType = "captureWallet"
        }));
    }

    // 10:30 → 10:45 in Vietnam
    private static GatewayCheckoutRequest CheckoutRequest(decimal amount = 3_000_000m) => new(
        PaymentId,
        InvoiceId,
        amount,
        "Invoice INV-202611-0001",
        "127.0.0.1",
        new DateTimeOffset(2026, 11, 27, 3, 30, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 11, 27, 3, 45, 0, TimeSpan.Zero),
        Credentials);

    private static Dictionary<string, string> IpnFields(string resultCode = "0", string amount = "3000000") => new()
    {
        ["partnerCode"] = PartnerCode,
        ["orderId"] = OrderId,
        ["requestId"] = OrderId,
        ["amount"] = amount,
        ["orderInfo"] = "Invoice INV-202611-0001",
        ["orderType"] = "momo_wallet",
        ["transId"] = "4088878653",
        ["resultCode"] = resultCode,
        ["message"] = "Successful.",
        ["payType"] = "qr",
        ["responseTime"] = "1764214500000",
        ["extraData"] = ""
    };

    private static Dictionary<string, string> Signed(
        Dictionary<string, string> fields, string secretKey = SecretKey, string accessKey = AccessKey) =>
        new(fields)
        {
            [MoMoSignature.SignatureField] = MoMoSignature.Sign(
                MoMoSignature.BuildData(MoMoSignature.ResultFields, fields, accessKey), secretKey)
        };

    // What MoMo posts to the IPN: numbers as JSON numbers
    private static GatewayCallback IpnBody(Dictionary<string, string> fields) => new(
        new Dictionary<string, string>(),
        JsonSerializer.Serialize(fields.ToDictionary(
            f => f.Key,
            f => NumericFields.Contains(f.Key) ? (object)long.Parse(f.Value) : f.Value)));

    // What the return page posts back: the redirect's query string, all strings, plus our invoiceId
    private static GatewayCallback ReturnQuery(Dictionary<string, string> fields) =>
        new(new Dictionary<string, string>(fields) { ["invoiceId"] = InvoiceId.ToString() }, Body: null);

    private static Dictionary<string, string> ReadJsonFields(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! : p.Value.GetRawText());
    }

    private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
        new(status) { Content = JsonContent.Create(body) };

    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } =
            _ => Json(HttpStatusCode.OK, new { resultCode = 0, message = "Successful.", payUrl = PayUrl });

        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Like the real handler: a request the caller already cancelled is never sent
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return Respond(request);
        }
    }

    [Fact]
    public void Gateway_IsMomo() => Assert.Equal(PaymentGateway.Momo, _gateway.Gateway);

    [Fact]
    public void Sign_MatchesTheKnownVector() =>
        Assert.Equal(ExpectedCreateSignature, MoMoSignature.Sign(ExpectedCreateData, SecretKey));

    [Fact]
    public async Task CreateCheckout_PostsASignedOrderToMoMo()
    {
        await _gateway.CreateCheckoutAsync(CheckoutRequest());

        Assert.Equal(HttpMethod.Post, _handler.Request!.Method);
        Assert.Equal("https://test-payment.momo.vn/v2/gateway/api/create", _handler.Request.RequestUri!.ToString());
        var body = ReadJsonFields(_handler.RequestBody!);
        Assert.Equal(ExpectedCreateData, MoMoSignature.BuildData(MoMoSignature.CreateFields, body, AccessKey));
        Assert.Equal(ExpectedCreateSignature, body[MoMoSignature.SignatureField]);
        Assert.Equal(
            (PartnerCode, OrderId, OrderId, "3000000", "captureWallet", "vi", "15"),
            (body["partnerCode"], body["orderId"], body["requestId"], body["amount"], body["requestType"], body["lang"],
                body["orderExpireTime"]));
        Assert.Equal($"{RedirectUrl}?invoiceId={InvoiceId}", body["redirectUrl"]);
        Assert.DoesNotContain(AccessKey, _handler.RequestBody);
        Assert.DoesNotContain(SecretKey, _handler.RequestBody);
    }

    [Fact]
    public async Task CreateCheckout_AmountIsAJsonNumber()
    {
        await _gateway.CreateCheckoutAsync(CheckoutRequest());

        using var document = JsonDocument.Parse(_handler.RequestBody!);
        Assert.Equal(JsonValueKind.Number, document.RootElement.GetProperty("amount").ValueKind);
    }

    [Fact]
    public async Task CreateCheckout_Accepted_ReturnsThePayUrlAndMaskedPayloads()
    {
        var checkout = await _gateway.CreateCheckoutAsync(CheckoutRequest());

        Assert.Equal(PayUrl, checkout.PaymentUrl);
        Assert.DoesNotContain(ExpectedCreateSignature, checkout.RequestPayload);
        var request = JsonSerializer.Deserialize<Dictionary<string, string>>(checkout.RequestPayload)!;
        Assert.Equal(("***", OrderId), (request[MoMoSignature.SignatureField], request["orderId"]));
        var response = JsonSerializer.Deserialize<Dictionary<string, string>>(checkout.ResponsePayload!)!;
        Assert.Equal(PayUrl, response["payUrl"]);
    }

    [Fact]
    public async Task CreateCheckout_Refused_ThrowsWithoutTimeout()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, new { resultCode = 13, message = "Merchant authentication failed." });

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.False(ex.IsTimeout);
        Assert.Contains("13", ex.Message);
        Assert.NotNull(ex.RequestPayload);
        Assert.Equal("13", JsonSerializer.Deserialize<Dictionary<string, string>>(ex.ResponsePayload!)!["resultCode"]);
    }

    [Fact]
    public async Task CreateCheckout_AcceptedWithoutPayUrl_ThrowsWithoutTimeout()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, new { resultCode = 0, message = "Successful." });

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.False(ex.IsTimeout);
    }

    [Fact]
    public async Task CreateCheckout_Timeout_ThrowsATimeout()
    {
        _handler.Respond = _ => throw new TaskCanceledException("timeout", new TimeoutException());

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.True(ex.IsTimeout);
        Assert.NotNull(ex.RequestPayload);
    }

    [Fact]
    public async Task CreateCheckout_ConnectionError_ThrowsATimeout()
    {
        _handler.Respond = _ => throw new HttpRequestException("connection reset");

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.True(ex.IsTimeout);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    public async Task CreateCheckout_AnswerWithoutResult_IsATimeoutOnlyForServerErrors(HttpStatusCode status, bool isTimeout)
    {
        _handler.Respond = _ => new HttpResponseMessage(status) { Content = new StringContent("<html>error</html>") };

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.Equal(isTimeout, ex.IsTimeout);
        // payment_transactions.response_payload is jsonb: the HTML must arrive wrapped in valid JSON
        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(ex.ResponsePayload!)!;
        Assert.Equal(("<html>error</html>", ((int)status).ToString()), (payload["body"], payload["httpStatus"]));
    }

    // A JSON body without resultCode is no answer either: a 5xx may still have created the order
    [Theory]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    public async Task CreateCheckout_JsonWithoutResultCode_IsATimeoutOnlyForServerErrors(HttpStatusCode status, bool isTimeout)
    {
        _handler.Respond = _ => new HttpResponseMessage(status) { Content = new StringContent("{}") };

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        Assert.Equal(isTimeout, ex.IsTimeout);
        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(ex.ResponsePayload!)!;
        Assert.Equal(("{}", ((int)status).ToString()), (payload["body"], payload["httpStatus"]));
    }

    [Fact]
    public void Options_HttpsBaseUrl_IsAccepted() =>
        Assert.True(new MoMoOptions { BaseUrl = "https://test-payment.momo.vn" }.HasHttpsBaseUrl);

    [Theory]
    [InlineData("http://test-payment.momo.vn")]
    [InlineData("test-payment.momo.vn")]
    [InlineData("/v2/gateway")]
    [InlineData("")]
    public void Options_BaseUrlNotAbsoluteHttps_IsRejected(string baseUrl) =>
        Assert.False(new MoMoOptions { BaseUrl = baseUrl }.HasHttpsBaseUrl);

    [Fact]
    public async Task CreateCheckout_CancelledByTheCaller_IsNotAGatewayError()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _gateway.CreateCheckoutAsync(CheckoutRequest(), cancellation.Token));
    }

    [Theory]
    [InlineData(999)]
    [InlineData(50_000_001)]
    public async Task CreateCheckout_AmountOutOfRange_ThrowsWithoutCallingMoMo(decimal amount)
    {
        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(
            () => _gateway.CreateCheckoutAsync(CheckoutRequest(amount)));

        Assert.False(ex.IsTimeout);
        Assert.Null(_handler.Request);
    }

    [Theory]
    [InlineData(1_000)]
    [InlineData(50_000_000)]
    public async Task CreateCheckout_AmountAtTheLimits_IsSent(decimal amount)
    {
        await _gateway.CreateCheckoutAsync(CheckoutRequest(amount));

        Assert.NotNull(_handler.Request);
    }

    [Fact]
    public async Task CreateCheckout_WithoutAccessKey_ThrowsWithoutCallingMoMo()
    {
        var request = CheckoutRequest() with { Credentials = new GatewayCredentials(PartnerCode, SecretKey) };

        await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(request));

        Assert.Null(_handler.Request);
    }

    [Fact]
    public void VerifyCallback_IpnSignedLikeMoMo_IsValid()
    {
        var fields = Signed(IpnFields());

        Assert.Equal(ExpectedIpnSignature, fields[MoMoSignature.SignatureField]);
        Assert.True(_gateway.VerifyCallback(IpnBody(fields), Credentials));
    }

    [Fact]
    public void VerifyCallback_ReturnQueryWithTheInvoiceId_IsValid() =>
        Assert.True(_gateway.VerifyCallback(ReturnQuery(Signed(IpnFields())), Credentials));

    [Fact]
    public void VerifyCallback_TamperedAmount_IsInvalid()
    {
        var fields = Signed(IpnFields());
        fields["amount"] = "1000";

        Assert.False(_gateway.VerifyCallback(IpnBody(fields), Credentials));
    }

    [Fact]
    public void VerifyCallback_WrongSecretKey_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(IpnBody(Signed(IpnFields(), secretKey: "OTHERSECRET")), Credentials));

    [Fact]
    public void VerifyCallback_WrongAccessKey_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(IpnBody(Signed(IpnFields(), accessKey: "OTHERACCESSKEY")), Credentials));

    [Fact]
    public void VerifyCallback_OtherPartnerCode_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(
            IpnBody(Signed(IpnFields())), Credentials with { MerchantCode = "OTHERPARTNER" }));

    [Fact]
    public void VerifyCallback_CredentialsWithoutAccessKey_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(IpnBody(Signed(IpnFields())), new GatewayCredentials(PartnerCode, SecretKey)));

    [Fact]
    public void VerifyCallback_WithoutSignature_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(IpnBody(IpnFields()), Credentials));

    [Fact]
    public void ParseCallback_Success_ReadsTheIpnBody()
    {
        var data = _gateway.ParseCallback(IpnBody(Signed(IpnFields())));

        Assert.Equal((PaymentId, "4088878653", 3_000_000m, true, false, false),
            (data.PaymentId!.Value, data.GatewayTransactionId, data.Amount!.Value, data.IsSuccess, data.IsInProgress,
                data.IsSuspicious));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_764_214_500_000), data.PaidAt);
        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(data.Payload)!;
        Assert.Equal(("***", "4088878653"), (payload[MoMoSignature.SignatureField], payload["transId"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("9223372036854775807")]
    public void ParseCallback_UnreadableResponseTime_HasNoPaidAt(string responseTime)
    {
        var fields = IpnFields();
        fields["responseTime"] = responseTime;

        Assert.Null(_gateway.ParseCallback(ReturnQuery(fields)).PaidAt);
    }

    [Fact]
    public void ParseCallback_ReturnQuery_ReadsTheSameFields()
    {
        var data = _gateway.ParseCallback(ReturnQuery(Signed(IpnFields())));

        Assert.Equal((PaymentId, "4088878653", 3_000_000m, true),
            (data.PaymentId!.Value, data.GatewayTransactionId, data.Amount!.Value, data.IsSuccess));
    }

    [Theory]
    [InlineData("1006")] // declined by the user
    [InlineData("1005")] // expired
    [InlineData("49")]
    public void ParseCallback_Failure_HasNoTransactionId(string resultCode)
    {
        var data = _gateway.ParseCallback(IpnBody(Signed(IpnFields(resultCode))));

        Assert.Equal((false, false, (string?)null), (data.IsSuccess, data.IsInProgress, data.GatewayTransactionId));
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("7000")]
    [InlineData("7002")]
    [InlineData("8000")]
    [InlineData("9000")]
    public void ParseCallback_StillProcessing_IsInProgress(string resultCode)
    {
        var data = _gateway.ParseCallback(IpnBody(Signed(IpnFields(resultCode))));

        Assert.Equal((false, true, (string?)null), (data.IsSuccess, data.IsInProgress, data.GatewayTransactionId));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("")]
    public void ParseCallback_UnreadableBody_HasNoReference(string body)
    {
        var data = _gateway.ParseCallback(new GatewayCallback(new Dictionary<string, string>(), body));

        Assert.Equal(((Guid?)null, (decimal?)null, false), (data.PaymentId, data.Amount, data.IsSuccess));
    }

    public static TheoryData<GatewayCallbackOutcome> DecidedOutcomes() =>
        new(Enum.GetValues<GatewayCallbackOutcome>().Where(o => o != GatewayCallbackOutcome.Error));

    [Theory]
    [MemberData(nameof(DecidedOutcomes))]
    public void BuildCallbackResponse_DecidedOutcome_Answers204WithoutBody(GatewayCallbackOutcome outcome) =>
        Assert.Equal(new GatewayHttpResponse(204, null, null), _gateway.BuildCallbackResponse(outcome));

    // Processing failed and was rolled back: MoMo must deliver the IPN again
    [Fact]
    public void BuildCallbackResponse_Error_Answers500WithoutBody() =>
        Assert.Equal(new GatewayHttpResponse(500, null, null), _gateway.BuildCallbackResponse(GatewayCallbackOutcome.Error));

    [Fact]
    public async Task CreateCheckout_RedirectUrlWithAQuery_AddsTheInvoiceIdBeforeSigning()
    {
        var gateway = new MoMoGateway(new HttpClient(_handler), Options.Create(new MoMoOptions
        {
            BaseUrl = "https://test-payment.momo.vn",
            RedirectUrl = "https://app.test/momo-return?lang=vi",
            IpnUrl = IpnUrl,
            Lang = "vi"
        }));

        await gateway.CreateCheckoutAsync(CheckoutRequest());

        var body = ReadJsonFields(_handler.RequestBody!);
        Assert.Equal($"https://app.test/momo-return?lang=vi&invoiceId={InvoiceId}", body["redirectUrl"]);
        Assert.Equal(
            MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.CreateFields, body, AccessKey), SecretKey),
            body[MoMoSignature.SignatureField]);
    }

    [Fact]
    public async Task CreateCheckout_BaseUrlWithTrailingSlash_PostsToTheSameEndpoint()
    {
        var gateway = new MoMoGateway(new HttpClient(_handler), Options.Create(new MoMoOptions
        {
            BaseUrl = "https://test-payment.momo.vn/",
            RedirectUrl = RedirectUrl,
            IpnUrl = IpnUrl,
            Lang = "vi"
        }));

        await gateway.CreateCheckoutAsync(CheckoutRequest());

        Assert.Equal("https://test-payment.momo.vn/v2/gateway/api/create", _handler.Request!.RequestUri!.ToString());
    }

    [Fact]
    public async Task CreateCheckout_PayloadKeepsWhatWasSentWithoutTheSignature()
    {
        var checkout = await _gateway.CreateCheckoutAsync(CheckoutRequest());

        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(checkout.RequestPayload)!;
        Assert.Equal(
            ("15", "vi", "captureWallet", "3000000", $"{RedirectUrl}?invoiceId={InvoiceId}"),
            (payload["orderExpireTime"], payload["lang"], payload["requestType"], payload["amount"], payload["redirectUrl"]));
        Assert.DoesNotContain(SecretKey, checkout.RequestPayload);
        Assert.DoesNotContain(AccessKey, checkout.RequestPayload);
    }

    [Fact]
    public async Task CreateCheckout_ResponseWithASignature_IsMaskedInThePayload()
    {
        _handler.Respond = _ => Json(HttpStatusCode.OK, new
        {
            resultCode = 0,
            message = "Successful.",
            payUrl = PayUrl,
            signature = "response-signature"
        });

        var checkout = await _gateway.CreateCheckoutAsync(CheckoutRequest());

        Assert.DoesNotContain("response-signature", checkout.ResponsePayload);
        Assert.Equal("***", JsonSerializer.Deserialize<Dictionary<string, string>>(checkout.ResponsePayload!)!["signature"]);
    }

    [Fact]
    public async Task CreateCheckout_LongHtmlError_IsCutInThePayload()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.BadGateway)
        {
            Content = new StringContent(new string('x', 5_000))
        };

        var ex = await Assert.ThrowsAsync<PaymentGatewayException>(() => _gateway.CreateCheckoutAsync(CheckoutRequest()));

        var payload = JsonSerializer.Deserialize<Dictionary<string, string>>(ex.ResponsePayload!)!;
        Assert.Equal(2_000, payload["body"].Length);
    }

    [Fact]
    public void VerifyCallback_UppercaseSignature_IsValid()
    {
        var fields = Signed(IpnFields());
        fields[MoMoSignature.SignatureField] = fields[MoMoSignature.SignatureField].ToUpperInvariant();

        Assert.True(_gateway.VerifyCallback(IpnBody(fields), Credentials));
    }

    [Fact]
    public void VerifyCallback_UnreadableBody_IsInvalid() =>
        Assert.False(_gateway.VerifyCallback(new GatewayCallback(new Dictionary<string, string>(), "not json"), Credentials));

    [Fact]
    public void VerifyCallback_BodyWinsOverTheQuery()
    {
        // An IPN body signed with another key cannot be rescued by a valid query string
        var callback = new GatewayCallback(Signed(IpnFields()), IpnBody(Signed(IpnFields(), secretKey: "OTHER")).Body);

        Assert.False(_gateway.VerifyCallback(callback, Credentials));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-3000000")]
    [InlineData("3000000.5")]
    public void ParseCallback_AmountThatIsNotAWholeNumber_HasNoAmount(string amount)
    {
        var data = _gateway.ParseCallback(ReturnQuery(IpnFields(amount: amount)));

        Assert.Null(data.Amount);
    }

    [Theory]
    [InlineData("6f1c0b9a-2d4e-4f7a-9b3c-1d2e3f405162")] // a "D" Guid: we always send "N"
    [InlineData("not-a-guid")]
    public void ParseCallback_OrderIdNotOurs_HasNoPaymentId(string orderId)
    {
        var fields = IpnFields();
        fields["orderId"] = orderId;

        Assert.Null(_gateway.ParseCallback(ReturnQuery(fields)).PaymentId);
    }

    [Fact]
    public void ParseCallback_TransIdTooLongForTheColumn_IsDropped()
    {
        var fields = IpnFields();
        fields["transId"] = new string('9', 256);

        var data = _gateway.ParseCallback(ReturnQuery(fields));

        Assert.Equal((true, (string?)null), (data.IsSuccess, data.GatewayTransactionId));
    }

    [Fact]
    public void ParseCallback_AccessKeyInTheFields_IsMaskedInThePayload()
    {
        var fields = IpnFields();
        fields[MoMoSignature.AccessKeyField] = AccessKey;

        var data = _gateway.ParseCallback(ReturnQuery(fields));

        Assert.DoesNotContain(AccessKey, data.Payload);
    }

    [Fact]
    public void ParseCallback_NullValueInTheBody_IsReadAsEmpty()
    {
        var data = _gateway.ParseCallback(new GatewayCallback(
            new Dictionary<string, string>(),
            $$"""{"orderId":"{{OrderId}}","amount":3000000,"resultCode":0,"transId":null}"""));

        Assert.Equal((PaymentId, true, (string?)null), (data.PaymentId!.Value, data.IsSuccess, data.GatewayTransactionId));
    }

    [Fact]
    public void BuildData_MissingField_IsSignedAsEmpty() =>
        Assert.StartsWith(
            "accessKey=TESTACCESSKEY&amount=&extraData=&",
            MoMoSignature.BuildData(MoMoSignature.ResultFields, new Dictionary<string, string>(), AccessKey));

    private MoMoGateway GatewayWith(string requestType) =>
        new(new HttpClient(_handler), Options.Create(new MoMoOptions
        {
            BaseUrl = "https://test-payment.momo.vn",
            RedirectUrl = RedirectUrl,
            IpnUrl = IpnUrl,
            Lang = "vi",
            RequestType = requestType
        }));

    [Theory]
    [InlineData("payWithATM")]
    [InlineData("payWithCC")]
    [InlineData("payWithMethod")]
    public async Task CreateCheckout_ConfiguredRequestType_IsSentAndSigned(string requestType)
    {
        var checkout = await GatewayWith(requestType).CreateCheckoutAsync(CheckoutRequest());

        var body = ReadJsonFields(_handler.RequestBody!);
        Assert.Equal(requestType, body["requestType"]);
        Assert.Equal(
            MoMoSignature.Sign(MoMoSignature.BuildData(MoMoSignature.CreateFields, body, AccessKey), SecretKey),
            body[MoMoSignature.SignatureField]);
        Assert.NotEqual(ExpectedCreateSignature, body[MoMoSignature.SignatureField]);
        Assert.Equal(requestType, JsonSerializer.Deserialize<Dictionary<string, string>>(checkout.RequestPayload)!["requestType"]);
    }

    [Fact]
    public void Options_DefaultRequestType_OffersWalletAndCards()
    {
        var options = new MoMoOptions();

        Assert.Equal(("payWithMethod", true), (options.RequestType, options.HasKnownRequestType));
    }

    [Theory]
    [InlineData("captureWallet")]
    [InlineData("payWithATM")]
    [InlineData("payWithCC")]
    [InlineData("payWithMethod")]
    public void Options_KnownRequestType_IsAccepted(string requestType) =>
        Assert.True(new MoMoOptions { RequestType = requestType }.HasKnownRequestType);

    [Theory]
    [InlineData("payWithCard")]
    [InlineData("capturewallet")] // MoMo values are case-sensitive
    [InlineData(" captureWallet")]
    [InlineData("")]
    public void Options_UnknownRequestType_IsRejected(string requestType) =>
        Assert.False(new MoMoOptions { RequestType = requestType }.HasKnownRequestType);

    [Theory]
    [InlineData("napas")]
    [InlineData("credit")]
    public void ParseCallback_CardPayment_IsReadLikeAWalletPayment(string payType)
    {
        var fields = IpnFields();
        fields["payType"] = payType;

        var data = _gateway.ParseCallback(IpnBody(Signed(fields)));

        Assert.Equal((true, "4088878653"), (data.IsSuccess, data.GatewayTransactionId));
        Assert.True(_gateway.VerifyCallback(IpnBody(Signed(fields)), Credentials));
    }

    [Fact]
    public void VerifyCallback_PayTypeChangedAfterSigning_IsInvalid()
    {
        var fields = Signed(IpnFields());
        fields["payType"] = "credit";

        Assert.False(_gateway.VerifyCallback(IpnBody(fields), Credentials));
    }
}
