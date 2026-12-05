using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SBrain.Service;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class ServiceApiTests
{
    [TestMethod]
    public async Task Api_HacePublicoSoloElEstadoYPublicaOpenApi31ConBearer()
    {
        var directory = Directory.CreateTempSubdirectory("sbrain-api-");
        try
        {
            var options = new InstallationOptions(directory.FullName, []);
            var builder = WebApplication.CreateBuilder([]);
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
            builder.Services.AddSingleton(options);
            builder.Services.AddSingleton(_ => new InstallationState(options.DataDirectory));
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<VaultInstallation>();
            builder.Services.AddHostedService(provider => provider.GetRequiredService<VaultInstallation>());
            ServiceApi.Add(builder.Services, ServiceVersion.Api);
            await using var app = builder.Build();
            ServiceApi.Map(app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);
            var token = "sbk_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                   { DataSource = app.Services.GetRequiredService<InstallationState>().Database, Pooling = false }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO api_agents(name, hash, issued_at) VALUES ('prueba', $hash, 0)";
                command.Parameters.AddWithValue("$hash", SHA256.HashData(Encoding.UTF8.GetBytes(token)));
                Assert.AreEqual(1, command.ExecuteNonQuery());
            }
            await app.StartAsync();
            try
            {
                var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
                using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };
                var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/status");
                CollectionAssert.AreEquivalent(new[] { "system_version", "api_version", "contract_version", "ready" },
                    status.EnumerateObject().Select(property => property.Name).ToArray());
                Assert.AreEqual("1.0", status.GetProperty("api_version").GetString());
                Assert.AreEqual("0.1", status.GetProperty("contract_version").GetString());
                using var unauthenticated = await client.GetAsync("/api/v1/openapi.json");
                Assert.AreEqual(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
                Assert.AreEqual("Bearer", unauthenticated.Headers.WwwAuthenticate.Single().Scheme);
                var challenge = await unauthenticated.Content.ReadFromJsonAsync<JsonElement>();
                Assert.AreEqual("unauthorized", challenge.GetProperty("error").GetProperty("code").GetString());

                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var document = await client.GetFromJsonAsync<JsonElement>("/api/v1/openapi.json");
                StringAssert.StartsWith(document.GetProperty("openapi").GetString()!, "3.1.");
                Assert.AreEqual("1.0", document.GetProperty("info").GetProperty("version").GetString());
                Assert.IsTrue(document.GetProperty("paths").TryGetProperty("/api/v1/ops/search", out var search));
                Assert.IsTrue(search.GetProperty("post").GetProperty("security")[0].TryGetProperty("bearer", out _));
                Assert.IsFalse(document.GetProperty("paths").TryGetProperty("/api/v1/ops/submit_ingest", out _));
                Assert.IsFalse(document.GetProperty("paths").TryGetProperty("/api/v1/ops/archive_answer", out _));
                using var result = await client.PostAsJsonAsync("/api/v1/ops/search", new { query = "" });
                Assert.AreEqual(HttpStatusCode.BadRequest, result.StatusCode);
                var error = await result.Content.ReadFromJsonAsync<JsonElement>();
                Assert.AreEqual("invalid-arguments", error.GetProperty("error").GetProperty("code").GetString());
                using var invalid = await client.PostAsJsonAsync("/api/v1/ops/search", new { unexpected = true });
                Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
                var invalidBody = await invalid.Content.ReadFromJsonAsync<JsonElement>();
                Assert.AreEqual("invalid-arguments", invalidBody.GetProperty("error").GetProperty("code").GetString());
            }
            finally
            {
                await app.StopAsync();
            }

        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void Page_RecortaAlLimiteExactoSinConsumirLosElementosRestantes()
    {
        var values = new[] { "xxxx", "yyyy", "zzzz" };
        object Build(int size) => new { items = values.Take(size).ToArray(), next = size < values.Length ? size : (int?)null };
        var limit = JsonSerializer.Serialize(Build(2)).Length;
        var json = Microsoft.Extensions.Options.Options.Create(new Microsoft.AspNetCore.Http.Json.JsonOptions());
        var responses = new ApiResponses(new(".", [], ResponseChars: limit), json);

        var result = responses.Page(values.Length, values.Length, Build);

        var body = JsonSerializer.SerializeToElement(((Microsoft.AspNetCore.Http.IValueHttpResult)result).Value);
        CollectionAssert.AreEqual(new[] { "xxxx", "yyyy" },
            body.GetProperty("items").EnumerateArray().Select(value => value.GetString()).ToArray());
        Assert.AreEqual(2, body.GetProperty("next").GetInt32());
        var tooSmall = new ApiResponses(new(".", [], ResponseChars: 1), json)
            .Page(values.Length, values.Length, Build);
        Assert.AreEqual(413, ((Microsoft.AspNetCore.Http.IStatusCodeHttpResult)tooSmall).StatusCode);
    }
}
