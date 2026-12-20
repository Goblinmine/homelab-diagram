using System.Net;
using System.Security.Cryptography;
using System.Text;
using HomelabDiagram.Core.Model;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomelabDiagram.Server.Tests;

public class ServerTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Ping_and_config_answer()
    {
        var http = factory.WithWebHostBuilder(b => b.UseSetting("urls", "http://127.0.0.1:0")).CreateClient();
        var ping = await http.GetStringAsync("/api/ping");
        Assert.Contains("homelab-diagram", ping);
        var cfg = await http.GetStringAsync("/api/config");
        Assert.Contains("\"mode\":\"local\"", cfg);
    }

    [Fact]
    public async Task Shared_project_is_disabled_without_a_configured_path()
    {
        var http = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("urls", "http://127.0.0.1:0");
            b.UseSetting("HOMELAB_SHARED_PROJECT", "");
        }).CreateClient();

        var config = await http.GetStringAsync("/api/config");
        var project = await http.GetAsync("/api/project");

        Assert.Contains("\"sharedProject\":false", config);
        Assert.Equal(HttpStatusCode.NotFound, project.StatusCode);
    }

    [Fact]
    public async Task Missing_shared_project_is_initialized_as_a_normal_new_project()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();

            var response = await http.GetAsync("/api/project");
            var json = await response.Content.ReadAsStringAsync();
            var project = ProjectJson.Deserialize(json);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(json, await File.ReadAllTextAsync(path));
            Assert.Contains(project.Nodes, n => n is TitleNode { Id: "title" });
            Assert.Contains(project.Nodes, n => n is VlanTableNode { Id: "networks" });
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Get_and_head_return_canonical_revision_metadata_without_revealing_the_path()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "secret-name.homelab.json");
        try
        {
            var canonical = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Shared" } });
            await File.WriteAllTextAsync(path, canonical);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var expectedEtag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))}\"";

            var get = await http.GetAsync("/api/project");
            var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/project"));
            var config = await http.GetStringAsync("/api/config");

            Assert.Equal(canonical, await get.Content.ReadAsStringAsync());
            Assert.Equal(expectedEtag, get.Headers.ETag?.Tag);
            Assert.Contains("no-store", get.Headers.CacheControl?.ToString());
            Assert.Equal(expectedEtag, head.Headers.ETag?.Tag);
            Assert.Contains("no-store", head.Headers.CacheControl?.ToString());
            Assert.Empty(await head.Content.ReadAsByteArrayAsync());
            Assert.Contains("\"sharedProject\":true", config);
            Assert.DoesNotContain(path, config);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Local_shared_project_get_refuses_a_hostile_host_without_canonicalizing_the_file()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            const string original = "{\"meta\":{\"title\":\"Unchanged\"},\"schemaVersion\":3}";
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, "http://evil.example/api/project");

            var response = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Local_shared_project_put_refuses_a_hostile_host_without_changing_the_file()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var etag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(original)))}\"";
            using var request = new HttpRequestMessage(HttpMethod.Put, "http://evil.example/api/project")
            {
                Content = new StringContent(ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } }), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", etag);

            var response = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Put_requires_if_match_and_leaves_the_file_unchanged()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var replacement = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } });

            var response = await http.PutAsync("/api/project", new StringContent(replacement, Encoding.UTF8, "application/json"));

            Assert.Equal((HttpStatusCode)428, response.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Put_with_the_current_revision_saves_canonical_json_and_returns_the_new_revision()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            await File.WriteAllTextAsync(path, ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } }));
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var current = await http.GetAsync("/api/project");
            var submitted = "{\"meta\":{\"title\":\"After\"},\"schemaVersion\":3}";
            var expected = ProjectJson.Serialize(ProjectJson.Deserialize(submitted));
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new StringContent(submitted, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.Tag);

            var response = await http.SendAsync(request);
            var expectedEtag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(expected)))}\"";

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(expectedEtag, response.Headers.ETag?.Tag);
            Assert.Equal(expected, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Put_with_a_stale_revision_returns_the_current_revision_without_changing_the_file()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var current = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Current" } });
            await File.WriteAllTextAsync(path, current);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new StringContent(ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Stale save" } }), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", "\"STALE\"");

            var response = await http.SendAsync(request);
            var currentEtag = $"\"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(current)))}\"";

            Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
            Assert.Equal(currentEtag, response.Headers.ETag?.Tag);
            Assert.Equal(current, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("*", HttpStatusCode.NoContent, true)]
    [InlineData("\"STALE\", {etag}", HttpStatusCode.NoContent, true)]
    [InlineData("\"STALE-ONE\", \"STALE-TWO\"", HttpStatusCode.PreconditionFailed, false)]
    [InlineData("W/{etag}", HttpStatusCode.PreconditionFailed, false)]
    [InlineData("not-an-entity-tag", HttpStatusCode.BadRequest, false)]
    public async Task Put_applies_strong_if_match_semantics(string ifMatchTemplate, HttpStatusCode expectedStatus, bool expectedSaved)
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var current = await http.GetAsync("/api/project");
            var currentEtag = current.Headers.ETag!.Tag;
            var replacement = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "After" } });
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new StringContent(replacement, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", ifMatchTemplate.Replace("{etag}", currentEtag, StringComparison.Ordinal));

            var response = await http.SendAsync(request);

            Assert.Equal(expectedStatus, response.StatusCode);
            Assert.Equal(expectedSaved ? replacement : original, await File.ReadAllTextAsync(path));
            if (expectedStatus == HttpStatusCode.PreconditionFailed)
                Assert.Equal(currentEtag, response.Headers.ETag?.Tag);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"schemaVersion\":999,\"nodes\":[]}")]
    public async Task Corrupt_or_future_current_project_returns_sanitized_server_errors_without_changing_the_file(string currentBytes)
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "secret-current.homelab.json");
        try
        {
            await File.WriteAllTextAsync(path, currentBytes);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var get = await http.GetAsync("/api/project");
            var head = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/project"));
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new StringContent(ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Valid replacement" } }), Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", "*");
            var put = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.InternalServerError, get.StatusCode);
            Assert.Equal(HttpStatusCode.InternalServerError, head.StatusCode);
            Assert.Equal(HttpStatusCode.InternalServerError, put.StatusCode);
            foreach (var response in new[] { get, head, put })
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain(path, body);
                Assert.DoesNotContain(currentBytes, body);
            }
            Assert.Equal(currentBytes, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"schemaVersion\":999,\"nodes\":[]}")]
    [InlineData("{\"schemaVersion\":3,\"nodes\":[{\"kind\":\"future\",\"id\":\"x\"}]}")]
    public async Task Put_rejects_invalid_or_future_content_without_changing_the_file(string submitted)
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var current = await http.GetAsync("/api/project");
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new StringContent(submitted, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.Tag);

            var response = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Kestrel_put_accepts_exactly_32_mib_for_validation_and_rejects_one_byte_more()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            using var kestrelFactory = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            });
            kestrelFactory.UseKestrel(0);
            var http = kestrelFactory.CreateClient();
            var current = await http.GetAsync("/api/project");

            var atLimit = await PutBytesAsync(http, current.Headers.ETag!.Tag, 32 * 1024 * 1024);
            var overLimit = await PutBytesAsync(http, current.Headers.ETag.Tag, 32 * 1024 * 1024 + 1);

            Assert.Equal(HttpStatusCode.BadRequest, atLimit.StatusCode);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overLimit.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Put_rejects_a_body_larger_than_32_mib_without_changing_the_file()
    {
        var directory = Directory.CreateTempSubdirectory("homelab-shared-");
        var path = Path.Combine(directory.FullName, "shared.homelab.json");
        try
        {
            var original = ProjectJson.Serialize(new Project { Meta = new Meta { Title = "Before" } });
            await File.WriteAllTextAsync(path, original);
            var http = factory.WithWebHostBuilder(b =>
            {
                b.UseSetting("urls", "http://127.0.0.1:0");
                b.UseSetting("HOMELAB_SHARED_PROJECT", path);
            }).CreateClient();
            var current = await http.GetAsync("/api/project");
            using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
            {
                Content = new ByteArrayContent(new byte[32 * 1024 * 1024 + 1]),
            };
            request.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.Tag);

            var response = await http.SendAsync(request);

            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal(original, await File.ReadAllTextAsync(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task<HttpResponseMessage> PutBytesAsync(HttpClient http, string etag, int count)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/project")
        {
            Content = new ByteArrayContent(new byte[count]),
        };
        request.Headers.ExpectContinue = true;
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return await http.SendAsync(request);
    }

    [Fact]
    public async Task Lifetime_endpoint_rejects_plain_http()
    {
        var http = factory.WithWebHostBuilder(b => b.UseSetting("urls", "http://127.0.0.1:0")).CreateClient();
        var r = await http.GetAsync("/ws/lifetime");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
