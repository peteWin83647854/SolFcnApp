using Azure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using MyClassLib;
using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;

namespace FcnApp_;

public class Function1
{
    private readonly ILogger<Function1> logger;
    private readonly IHttpClientFactory httpClientFactory;

    public Function1(ILogger<Function1> _logger, IHttpClientFactory _httpClientFactory)
    {
        logger = _logger;
        httpClientFactory = _httpClientFactory;
    }

    [Function("Function1")]
    public async Task<IActionResult> Run([HttpTrigger(AuthorizationLevel.Function, "get", "post")] HttpRequest req)
    {
        logger.LogInformation("C# HTTP trigger function started asynchronous integration.");

        // Try read from query
        string theSource = "https://restful-api.dev/";
        string? sourceUrl = theSource;

        string? destinationUrl = "https://restful-api.dev/";

        // If not present in query, try read JSON body
        if (string.IsNullOrWhiteSpace(sourceUrl) || string.IsNullOrWhiteSpace(destinationUrl))
        {
            try
            {
                req.Body.Position = 0;
            }
            catch
            {
                // Some hosts don't support seeking; ignore
            }

            using var sr = new StreamReader(req.Body, Encoding.UTF8);
            var body = await sr.ReadToEndAsync();
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (string.IsNullOrWhiteSpace(sourceUrl) && doc.RootElement.TryGetProperty("sourceUrl", out var sProp))
                    {
                        sourceUrl = sProp.GetString();
                    }

                    if (string.IsNullOrWhiteSpace(destinationUrl) && doc.RootElement.TryGetProperty("destinationUrl", out var dProp))
                    {
                        destinationUrl = dProp.GetString();
                    }
                }
                catch (JsonException ex)
                {
                    logger.LogWarning(ex, "Request body is not valid JSON.");
                }
            }
        }

        if (string.IsNullOrWhiteSpace(sourceUrl) || string.IsNullOrWhiteSpace(destinationUrl))
        {
            return new BadRequestObjectResult("Please provide both 'sourceUrl' and 'destinationUrl' as query parameters or in the JSON body.");
        }

        try
        {
            // GET from source
            var streamUp = httpClientFactory.CreateClient("StreamUp");
            
            logger.LogInformation("Requesting source URL: {SourceUrl}", sourceUrl);
            using var getResponse = await streamUp.GetAsync(sourceUrl);
            if (!getResponse.IsSuccessStatusCode)
            {
                var msg = $"StreamUp GET failed with {(int)getResponse.StatusCode} ({getResponse.ReasonPhrase}).";
                logger.LogError(msg);
                return new ObjectResult(new { error = msg }) { StatusCode = (int)getResponse.StatusCode };
            }

            string upstreamContent = await getResponse.Content.ReadAsStringAsync();
            string payload;

            // Defensive check: verify content-type and first token before parsing
            var mediaType = getResponse.Content.Headers.ContentType?.MediaType;
            var trimmed = (upstreamContent ?? string.Empty).TrimStart();

            List<MobilePhone>? phones = null;   
            // If upstream is not JSON or doesn't start with { or [, forward raw content
            if (!(mediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false)
                || trimmed.Length == 0
                || (trimmed[0] != '{' && trimmed[0] != '['))
            {
                logger.LogWarning("Upstream returned non-JSON or content does not start with JSON token. Content-Type={ContentType}. First 200 chars: {Snippet}",
                    mediaType,
                    trimmed.Length <= 200 ? trimmed : trimmed.Substring(0, 200));
                payload = upstreamContent;
            }
            else
            {
                // safe JSON processing: deserialize directly from stream or string once
                var deserializeOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                try
                {
                    using var doc = JsonDocument.Parse(upstreamContent);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        phones = JsonSerializer.Deserialize<List<MobilePhone>>(upstreamContent, deserializeOptions);
                    }
                    else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        var single = JsonSerializer.Deserialize<MobilePhone>(upstreamContent, deserializeOptions);
                        if (single is not null)
                        {
                            phones = new List<MobilePhone> { single };
                        }
                    }
                    else
                    {
                        // Not array or object: forward raw content
                        logger.LogWarning("Upstream JSON root is not an object or array; forwarding raw content.");
                    }

                    if (phones is not null)
                    {
                        // Normalize to downstream JSON with camelCase property names.
                        var serializeOptions = new JsonSerializerOptions
                        {
                            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                            WriteIndented = false
                        };
                        payload = JsonSerializer.Serialize(phones, serializeOptions);
                    }
                    else
                    {
                        // Parsing succeeded but didn't produce MobilePhone objects; forward original content.
                        payload = upstreamContent;
                    }
                }
                catch (JsonException je)
                {
                    logger.LogWarning(je, "Upstream content not valid JSON. Forwarding raw content.");
                    payload = upstreamContent;
                }
            }

            // POST to destination
            var streamDown = httpClientFactory.CreateClient("StreamDown");
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            logger.LogInformation("Posting payload to destination URL: {DestinationUrl}", destinationUrl);
            using var postResponse = await streamDown.PostAsync(destinationUrl, content);

            if (!postResponse.IsSuccessStatusCode)
            {
                var bodyText = await postResponse.Content.ReadAsStringAsync();
                var msg = $"StreamDown POST failed with {(int)postResponse.StatusCode} ({postResponse.ReasonPhrase}). Response body: {bodyText}";
                logger.LogError(msg);
                return new ObjectResult(new { error = msg }) { StatusCode = (int)postResponse.StatusCode };
            }

            var streamDownResult = await postResponse.Content.ReadAsStringAsync();

            logger.LogInformation("Asynchronous integration completed successfully.");
            return new OkObjectResult(new
            {
                message = "Integration succeeded",
                sourceUrl,
                destinationUrl,
                StreamUpStatus = (int)getResponse.StatusCode,
                StreamDownStatus = (int)postResponse.StatusCode,
                recordsForwarded = 0,
                streamDownResult
            });
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "HTTP request failed during integration.");
            return new ObjectResult(new { error = "HTTP request failed", details = ex.Message }) { StatusCode = 502 };
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error during integration.");
            return new ObjectResult(new { error = "Unexpected error", details = ex.Message }) { StatusCode = 500 };
        }
    }

    private Task<string> getBody()
    {
        // Construct the object model and serialize it to valid JSON.
        var r = new MobilePhone
        {
            name = "Apple MacBook Pro 16",
            data = new MobilePhoneData
            {
                year = 2019,
                price = 1849.99,
                CPUmodel = "Intel Core i9",
                Harddisksize = "342 TB"
            }
        };

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };

        string json = JsonSerializer.Serialize(r, options);
        return Task.FromResult(json);
    }
}