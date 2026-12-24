using System;
using System.IO;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpHost.Tests
{
    public class ExportWrittenTests
    {
        [Fact]
        public void An_older_file_left_as_it_was_is_not_an_export()
        {
            var path = Path.Combine(Path.GetTempPath(), "corelmcp-" + Guid.NewGuid().ToString("N") + ".dxf");
            Assert.Null(ExportTools.Written(path));
            try
            {
                File.WriteAllText(path, "old");
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
                var before = ExportTools.Written(path);
                Assert.Equal(before, ExportTools.Written(path));
                File.WriteAllText(path, "new");
                Assert.NotEqual(before, ExportTools.Written(path));

                // However soon the next comes after it.
                for (var i = 0; i < 9; i++)
                {
                    before = ExportTools.Before(path);
                    File.WriteAllText(path, "new");
                    Assert.NotEqual(before, ExportTools.Written(path));
                }
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
