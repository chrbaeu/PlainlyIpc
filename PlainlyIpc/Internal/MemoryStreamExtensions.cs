using System.IO;

namespace PlainlyIpc.Internal;

internal static class MemoryStreamExtensions
{
    public static void WriteInt(this MemoryStream memoryStream, int val)
    {
        memoryStream.Write(BitConverter.GetBytes(val), 0, 4);
    }

    public static int ReadInt(this MemoryStream memoryStream)
    {
        return BitConverter.ToInt32(memoryStream.ReadData(sizeof(int)), 0);
    }

    public static void WriteLong(this MemoryStream memoryStream, long val)
    {
        memoryStream.Write(BitConverter.GetBytes(val), 0, 8);
    }

    public static long ReadLong(this MemoryStream memoryStream)
    {
        return BitConverter.ToInt64(memoryStream.ReadData(sizeof(long)), 0);
    }

    public static void WriteArray(this MemoryStream memoryStream, byte[] arr)
    {
        memoryStream.WriteInt(arr.Length);
        memoryStream.Write(arr, 0, arr.Length);
    }

    public static void WriteArrayArray(this MemoryStream memoryStream, byte[][] arr)
    {
        memoryStream.WriteInt(arr.Length);
        foreach (byte[] itemBytes in arr)
        {
            memoryStream.WriteArray(itemBytes);
        }
    }

    public static byte[] ReadArray(this MemoryStream memoryStream)
    {
        int payloadLength = memoryStream.ReadInt();
        return memoryStream.ReadData(payloadLength);
    }

    public static byte[][] ReadArrayArray(this MemoryStream memoryStream)
    {
        int arrayLength = memoryStream.ReadInt();
        if (arrayLength < 0 || arrayLength > (memoryStream.Length - memoryStream.Position) / sizeof(int))
        {
            throw new InvalidDataException("Invalid array length.");
        }
        byte[][] result = new byte[arrayLength][];
        for (int i = 0; i < arrayLength; i++)
        {
            result[i] = memoryStream.ReadArray();
        }
        return result;
    }

    public static void WriteUtf8String(this MemoryStream memoryStream, string str)
    {
        byte[] strBytes = Encoding.UTF8.GetBytes(str);
        memoryStream.Write(strBytes, 0, strBytes.Length);
        memoryStream.WriteByte(0);
    }

    public static string ReadUtf8String(this MemoryStream memoryStream)
    {
        long originalPosition = memoryStream.Position;
        while (true)
        {
            int value = memoryStream.ReadByte();
            if (value == -1) { throw new InvalidDataException("Missing string terminator."); }
            if (value == 0) { break; }
        }
        long positionAfterReadingZero = memoryStream.Position;
        memoryStream.Seek(originalPosition, SeekOrigin.Begin);
        byte[] utf8Bytes = memoryStream.ReadData((int)(positionAfterReadingZero - originalPosition - 1));
        memoryStream.ReadByte();
        return Encoding.UTF8.GetString(utf8Bytes);
    }

    public static byte[] ReadData(this MemoryStream memoryStream, int bytes)
    {
        if (bytes < 0) { throw new InvalidDataException("Negative payload length."); }
        if (bytes > memoryStream.Length - memoryStream.Position) { throw new EndOfStreamException(); }

        byte[] payloadBytes = new byte[bytes];
#if NET8_0_OR_GREATER
        memoryStream.ReadExactly(payloadBytes, 0, bytes);
#else
        int offset = 0;
        while (offset < bytes)
        {
            int read = memoryStream.Read(payloadBytes, offset, bytes - offset);
            if (read == 0) { throw new EndOfStreamException(); }
            offset += read;
        }
#endif
        return payloadBytes;
    }

#if NETSTANDARD

    public static void Write(this MemoryStream memoryStream, byte[] data)
    {
        memoryStream.Write(data, 0, data.Length);
    }

    public static void Write(this MemoryStream memoryStream, ReadOnlySpan<byte> data)
    {
        memoryStream.Write(data.ToArray(), 0, data.Length);
    }

#endif

}
