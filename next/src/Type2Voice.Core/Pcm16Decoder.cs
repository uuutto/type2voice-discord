namespace Type2Voice.Core;

public sealed class Pcm16Decoder
{
    private int lowByte = -1;

    public float[] Decode(ReadOnlySpan<byte> bytes)
    {
        var output = new float[(bytes.Length + (lowByte >= 0 ? 1 : 0)) / 2];
        var position = 0;
        foreach (var value in bytes)
        {
            if (lowByte < 0) lowByte = value;
            else
            {
                output[position++] = unchecked((short)(lowByte | value << 8)) / 32768f;
                lowByte = -1;
            }
        }
        return output;
    }

    public void Complete()
    {
        if (lowByte >= 0) throw new InvalidDataException("PCM stream ended inside a sample.");
    }
}
