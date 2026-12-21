using System;
using System.IO;

namespace OriaAI.Content.Systems
{
    // tModLoader packets carry a 16-bit length. Modded item state in a full
    // roster can exceed this; split before creating ModPackets. Only the server
    // sends frames. Ordered delivery, one bounded in-flight roster per client.
    internal static class AgentSnapshotFrames
    {
        internal const int FrameSize = 24000;
        internal const int MaximumSize = 8 * 1024 * 1024;
        internal static void Write(BinaryWriter writer, uint revision, byte[] payload, int offset)
        {
            int length = Math.Min(FrameSize, payload.Length - offset);
            writer.Write(revision); writer.Write(payload.Length); writer.Write(offset);
            writer.Write((ushort)length); writer.Write(payload, offset, length);
        }

        internal sealed class Receiver
        {
            private byte[] _pending;
            private uint _revision;
            private int _written;
            internal void Reset() { _pending = null; _written = 0; }
            internal byte[] Read(BinaryReader reader)
            {
                uint revision = reader.ReadUInt32();
                int total = reader.ReadInt32(), offset = reader.ReadInt32();
                int length = reader.ReadUInt16();
                if (total < 1 || total > MaximumSize || offset < 0 || offset >= total ||
                    length != Math.Min(FrameSize, total - offset)) { Reset(); return null; }
                if (offset == 0) { _pending = new byte[total]; _written = 0; _revision = revision; }
                if (_pending == null || _pending.Length != total || revision != _revision || _written != offset)
                { Reset(); return null; }
                int remaining = length;
                while (remaining > 0)
                {
                    int read = reader.Read(_pending, _written, remaining);
                    if (read == 0) { Reset(); return null; }
                    remaining -= read;
                    _written += read;
                }
                if (_written != total) return null;
                var completed = _pending;
                Reset();
                return completed;
            }
        }
    }
}
