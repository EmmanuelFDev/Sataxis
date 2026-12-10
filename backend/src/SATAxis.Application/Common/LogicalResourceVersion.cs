using System.Buffers.Binary;

namespace SATAxis.Application.Common;

/// <summary>Token opaco para agregados que ya disponen de una versión lógica persistida.</summary>
public static class LogicalResourceVersion
{
    public static byte[] Encode(long version)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(bytes, version);
        return bytes;
    }
}
