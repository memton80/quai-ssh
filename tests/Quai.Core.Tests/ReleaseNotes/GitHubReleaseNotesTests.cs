using System.Net;
using System.Text;
using Quai.Core.ReleaseNotes;
using Quai.Core.Updates;

namespace Quai.Core.Tests.ReleaseNotes;

public class GitHubReleaseNotesTests
{
    [Fact]
    public async Task The_notes_are_read_at_the_tag_of_the_release_without_any_credential()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, "## 1.3.0 · Été");
        using var github = new GitHubReleaseSource(handler);

        var text = await ((IReleaseNotesSource)github).GetAsync("v1.3.0", TestContext.Current.CancellationToken);

        Assert.Equal("## 1.3.0 · Été", text);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://api.github.com/repos/memton80/quai-ssh/contents/CHANGELOG.md?ref=v1.3.0", request.RequestUri!.AbsoluteUri);
        Assert.Equal("application/vnd.github.raw+json", request.Headers.Accept.ToString());
        Assert.StartsWith("Quai/", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
        Assert.Null(request.Headers.Authorization);
    }

    [Fact]
    public async Task The_tag_cannot_change_the_address()
    {
        var handler = new RecordingHandler(HttpStatusCode.OK, string.Empty);
        using var github = new GitHubReleaseSource(handler);

        await ((IReleaseNotesSource)github).GetAsync("v1&x=/../y", TestContext.Current.CancellationToken);

        Assert.Equal("https://api.github.com/repos/memton80/quai-ssh/contents/CHANGELOG.md?ref=v1%26x%3D%2F..%2Fy", handler.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task A_release_without_the_file_is_not_an_error()
    {
        using var github = new GitHubReleaseSource(new RecordingHandler(HttpStatusCode.NotFound, "{}"));

        Assert.Null(await ((IReleaseNotesSource)github).GetAsync("v1.0.0", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_github_error_or_an_oversized_answer_is_reported_to_the_caller()
    {
        using var limited = new GitHubReleaseSource(new RecordingHandler(HttpStatusCode.Forbidden, "{}"));
        using var oversized = new GitHubReleaseSource(new RecordingHandler(HttpStatusCode.OK, new string('a', GitHubReleaseSource.MaxResponseSize + 1)));

        await Assert.ThrowsAsync<HttpRequestException>(() => ((IReleaseNotesSource)limited).GetAsync("v1.0.0", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<HttpRequestException>(() => ((IReleaseNotesSource)oversized).GetAsync("v1.0.0", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("1.2.7", "https://github.com/memton80/quai-ssh/releases/tag/v1.2.7")]
    [InlineData("1.0.0", "https://github.com/memton80/quai-ssh/releases/tag/V1.0.0")] // étiquette créée à la main, avec une majuscule
    public void Each_version_has_its_page(string version, string expected) =>
        Assert.Equal(expected, GitHubReleaseSource.VersionPage(version).AbsoluteUri);

    private sealed class RecordingHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/octet-stream") });
        }
    }
}
