using System.Text.Json;

namespace Thambi.Core.Tests;

/// <summary>A table in Tests/fixtures that the Mac's tests read too. One that can't be found fails the
/// test, or it would prove nothing.</summary>
internal static class Fixture
{
    public static JsonElement Json(params string[] path)
    {
        var name = "Tests/fixtures/" + string.Join('/', path);
        using var document = JsonDocument.Parse(MarkRepository.Text(name.Split('/')) ?? throw new FileNotFoundException(name));
        return document.RootElement.Clone();
    }
}
