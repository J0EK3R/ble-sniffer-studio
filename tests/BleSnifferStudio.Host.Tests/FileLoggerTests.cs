// Tests of the rotating file logger.

using Microsoft.Extensions.Logging;
using Xunit;

namespace BleSnifferStudio.Host.Tests;

public class FileLoggerTests
{
    [Fact]
    public void LogFileRotatesAfterOneMegabyte()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bss-log-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "studio.log");
        try
        {
            using (var provider = new FileLoggerProvider(path))
            {
                var log = provider.CreateLogger("test");
                var line = new string('x', 1000);
                for (var i = 0; i < 1500; i++)
                {
                    log.LogInformation("{Line}", line);
                }
            }

            Assert.True(File.Exists(path + ".1"));
            Assert.True(new FileInfo(path).Length < 1_100_000);
            Assert.Contains("INFORMATION test:", File.ReadLines(path).First());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
