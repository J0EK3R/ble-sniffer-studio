// Contract test: the tool list must equal the one of the Python bridge (names, descriptions, schemas, key order).

using System.Text.Json.Nodes;
using BleSnifferStudio.Engine;
using BleSnifferStudio.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BleSnifferStudio.Mcp.Tests;

public class ToolsContractTests
{
    [Fact]
    public void ToolListMatchesPythonBridge()
    {
        var expected = Vectors.Load("tools-list.json").AsArray();
        var actual = new JsonArray(Tools.Build().Select(t => (JsonNode)t.ToJson()).ToArray());
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            JsonAssert.Equal(expected[i], actual[i], "$[" + expected[i]!["name"] + "]");
        }
    }
}
