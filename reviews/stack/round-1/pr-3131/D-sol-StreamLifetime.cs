using System;
using System.IO;
using System.Runtime.CompilerServices;
using FluentAssertions;
using LiteDB.Engine;
using Xunit;

namespace LiteDB.Tests.Engine
{
    public class GroupCommit_Tests_DSol
    {
        [Theory]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void Abandoned_file_facade_captured_by_auxiliary_stream_can_be_collected(bool hosted, bool log)
        {
            using var file = new TempFile();
            var weak = Abandon(file.Filename, hosted, log);
            try
            {
                for (var attempt = 0; attempt < 8 && weak.IsAlive; attempt++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                weak.IsAlive.Should().BeFalse("the process host must not root a facade through its custom stream");
            }
            finally { (weak.Target as LiteEngine)?.Dispose(); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Abandon(string filename, bool hosted, bool log)
        {
            var stream = new RequestStream();
            var settings = new EngineSettings { Filename = filename };
            if (!hosted) settings.DataStream = new MemoryStream();
            if (log) settings.LogStream = stream;
            else settings.TempStream = stream;
            var engine = new LiteEngine(settings);
            stream.RequestEngine = engine;
            engine.Insert("rows", new[] { new BsonDocument { ["_id"] = 1 } }, BsonAutoId.Int32);
            return new WeakReference(engine);
        }

        private sealed class RequestStream : MemoryStream
        {
            internal LiteEngine RequestEngine;
        }
    }
}
