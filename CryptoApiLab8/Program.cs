using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

Console.OutputEncoding = System.Text.Encoding.UTF8;

using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(AppConstants.RequestTimeoutSeconds));
using var httpClient = CreateHttpClient();

var cryptoApiClient = new CoinGeckoApiClient(httpClient);

Console.WriteLine("Лабораторна робота №8. Варіант 6. Кобилинський Нікіта");
Console.WriteLine("Програма отримує ім'я криптовалюти, символ і опис через CoinGecko API.");
Console.WriteLine("Приклади id криптовалюти: bitcoin, ethereum, tether, solana, cardano");
Console.Write("Введіть id криптовалюти: ");

var coinId = Console.ReadLine();

if (!InputValidator.TryValidateCoinId(coinId, out var normalizedCoinId, out var validationError))
{
    Console.WriteLine(validationError);
    return;
}

try
{
    var coinInfo = await cryptoApiClient.GetCoinInfoAsync(normalizedCoinId, cancellationTokenSource.Token);

    Console.WriteLine();
    Console.WriteLine("Результат:");
    Console.WriteLine($"Ім'я криптовалюти: {coinInfo.Name}");
    Console.WriteLine($"Символ: {coinInfo.Symbol.ToUpperInvariant()}");
    Console.WriteLine($"Опис: {coinInfo.Description}");
}
catch (CoinNotFoundException ex)
{
    Console.WriteLine(ex.Message);
}
catch (ApiRateLimitException ex)
{
    Console.WriteLine(ex.Message);
}
catch (ExternalApiException ex)
{
    Console.WriteLine(ex.Message);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Помилка: перевищено час очікування відповіді від API.");
}
catch (Exception ex)
{
    Console.WriteLine($"Невідома помилка: {ex.Message}");
}

static HttpClient CreateHttpClient()
{
    var httpClient = new HttpClient
    {
        BaseAddress = new Uri(AppConstants.CoinGeckoBaseUrl),
        Timeout = TimeSpan.FromSeconds(AppConstants.RequestTimeoutSeconds)
    };

    httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(
        AppConstants.ApplicationName,
        AppConstants.ApplicationVersion));

    httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(AppConstants.JsonMediaType));

    return httpClient;
}

static class AppConstants
{
    public const string ApplicationName = "CryptoApiLab8";
    public const string ApplicationVersion = "1.0";
    public const string CoinGeckoBaseUrl = "https://api.coingecko.com/api/v3/";
    public const string JsonMediaType = "application/json";
    public const string CoinDetailsEndpointTemplate = "coins/{0}";
    public const string CoinDetailsQueryString = "localization=false&tickers=false&market_data=false&community_data=false&developer_data=false&sparkline=false";
    public const int RequestTimeoutSeconds = 20;
    public const int MaxDescriptionLength = 700;
    public const int MinCoinIdLength = 2;
    public const int MaxCoinIdLength = 80;
}

static class InputValidator
{
    private static readonly Regex CoinIdRegex = new("^[a-z0-9-]+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool TryValidateCoinId(string? input, out string coinId, out string errorMessage)
    {
        coinId = input?.Trim().ToLowerInvariant() ?? string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(coinId))
        {
            errorMessage = "Помилка: id криптовалюти не може бути порожнім.";
            return false;
        }

        if (coinId.Length < AppConstants.MinCoinIdLength || coinId.Length > AppConstants.MaxCoinIdLength)
        {
            errorMessage = $"Помилка: id криптовалюти має містити від {AppConstants.MinCoinIdLength} до {AppConstants.MaxCoinIdLength} символів.";
            return false;
        }

        if (!CoinIdRegex.IsMatch(coinId))
        {
            errorMessage = "Помилка: id криптовалюти може містити лише латинські літери, цифри та дефіс.";
            return false;
        }

        return true;
    }
}

sealed class CoinGeckoApiClient
{
    private static readonly JsonSerializerOptions JsonSerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public CoinGeckoApiClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<CoinInfo> GetCoinInfoAsync(string coinId, CancellationToken cancellationToken)
    {
        var requestUri = BuildCoinDetailsRequestUri(coinId);

        using var response = await _httpClient.GetAsync(requestUri, cancellationToken);

        await EnsureSuccessfulResponseAsync(response, coinId, cancellationToken);

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);

        var coinDetails = await JsonSerializer.DeserializeAsync<CoinDetailsResponse>(
            responseStream,
            JsonSerializerOptions,
            cancellationToken);

        if (coinDetails is null)
        {
            throw new ExternalApiException("Помилка: API повернув порожню або некоректну відповідь.");
        }

        return MapToCoinInfo(coinDetails);
    }

    private static string BuildCoinDetailsRequestUri(string coinId)
    {
        var endpoint = string.Format(AppConstants.CoinDetailsEndpointTemplate, Uri.EscapeDataString(coinId));
        return $"{endpoint}?{AppConstants.CoinDetailsQueryString}";
    }

    private static async Task EnsureSuccessfulResponseAsync(HttpResponseMessage response, string coinId, CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new CoinNotFoundException($"Криптовалюту з id '{coinId}' не знайдено. Перевірте id через endpoint /coins/list.");
        }

        if ((int)response.StatusCode == 429)
        {
            throw new ApiRateLimitException("API тимчасово обмежив кількість запитів. Спробуйте пізніше.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            throw new ExternalApiException(
                $"Помилка API. HTTP status: {(int)response.StatusCode} {response.ReasonPhrase}. Відповідь: {TrimForConsole(responseBody)}");
        }
    }

    private static CoinInfo MapToCoinInfo(CoinDetailsResponse response)
    {
        var name = string.IsNullOrWhiteSpace(response.Name)
            ? "Немає даних"
            : response.Name;

        var symbol = string.IsNullOrWhiteSpace(response.Symbol)
            ? "Немає даних"
            : response.Symbol;

        var description = ExtractEnglishDescription(response.Description);

        return new CoinInfo(name, symbol, description);
    }

    private static string ExtractEnglishDescription(CoinDescriptionResponse? description)
    {
        if (string.IsNullOrWhiteSpace(description?.English))
        {
            return "Опис відсутній.";
        }

        return TextFormatter.CleanHtmlAndLimit(description.English, AppConstants.MaxDescriptionLength);
    }

    private static string TrimForConsole(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "порожня відповідь";
        }

        var normalized = TextFormatter.NormalizeWhitespaces(value);
        return normalized.Length <= 300 ? normalized : normalized[..300] + "...";
    }
}

static class TextFormatter
{
    private static readonly Regex HtmlTagRegex = new("<.*?>", RegexOptions.Compiled);
    private static readonly Regex WhitespacesRegex = new(@"\s+", RegexOptions.Compiled);

    public static string CleanHtmlAndLimit(string value, int maxLength)
    {
        var withoutHtml = HtmlTagRegex.Replace(value, string.Empty);
        var decoded = WebUtility.HtmlDecode(withoutHtml);
        var normalized = NormalizeWhitespaces(decoded);

        return normalized.Length <= maxLength
            ? normalized
            : normalized[..maxLength] + "...";
    }

    public static string NormalizeWhitespaces(string value)
    {
        return WhitespacesRegex.Replace(value, " ").Trim();
    }
}

sealed record CoinInfo(string Name, string Symbol, string Description);

sealed record CoinDetailsResponse(
    string? Name,
    string? Symbol,
    CoinDescriptionResponse? Description);

sealed record CoinDescriptionResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("en")]
    string? English);

sealed class CoinNotFoundException(string message) : Exception(message);

sealed class ApiRateLimitException(string message) : Exception(message);

sealed class ExternalApiException(string message) : Exception(message);