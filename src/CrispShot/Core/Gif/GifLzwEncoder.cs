using System;
using System.IO;

namespace CrispShot.Core.Gif;

/// <summary>
/// GIF's variable-width LZW for 8-bit indices, written as 255-byte sub-blocks. Reused across
/// frames: the string table is an open-addressing hash cleared with each Clear code.
/// </summary>
internal sealed class GifLzwEncoder
{
    private const int MinCodeSize = 8;
    private const int ClearCode = 1 << MinCodeSize;
    private const int EndCode = ClearCode + 1;
    private const int FirstFree = ClearCode + 2;
    private const int MaxCodes = 4096;
    private const int HashSize = 1 << 14;
    private const int HashMask = HashSize - 1;

    // key = prefix << 8 | byte (20 bits) + 1, so 0 means empty.
    private readonly int[] _keys = new int[HashSize];
    private readonly short[] _codes = new short[HashSize];
    private readonly byte[] _block = new byte[256];
    private Stream _out = Stream.Null;
    private int _blockLength;
    private int _bitBuffer;
    private int _bitCount;
    private int _codeSize;
    private int _next;

    public void Encode(byte[] indices, int count, Stream output)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        _out = output;
        _blockLength = 0;
        _bitBuffer = 0;
        _bitCount = 0;
        output.WriteByte(MinCodeSize);
        Reset();
        Emit(ClearCode);

        int prefix = indices[0];
        for (int i = 1; i < count; i++)
        {
            int k = indices[i];
            int key = (prefix << 8 | k) + 1;
            int slot = Hash(key);
            while (_keys[slot] != 0 && _keys[slot] != key) slot = (slot + 1) & HashMask;
            if (_keys[slot] == key)
            {
                prefix = _codes[slot];
                continue;
            }
            Emit(prefix);
            if (_next < MaxCodes)
            {
                _keys[slot] = key;
                _codes[slot] = (short)_next;
                _next++;
                // The decoder adds its entry one code later, so it widens when its table size
                // reaches 2^n; that is the moment ours passes 2^n.
                if (_next > 1 << _codeSize && _codeSize < 12) _codeSize++;
            }
            else
            {
                Emit(ClearCode);
                Reset();
            }
            prefix = k;
        }
        Emit(prefix);
        // The decoder still adds an entry after the last code, which may widen the end code.
        if (_next < MaxCodes && _next + 1 > 1 << _codeSize && _codeSize < 12) _codeSize++;
        Emit(EndCode);
        if (_bitCount > 0) PutByte(_bitBuffer & 0xFF);
        FlushBlock();
        output.WriteByte(0);
        _out = Stream.Null;
    }

    private static int Hash(int key) => (int)(((uint)key * 2654435761u) >> 18) & HashMask;

    private void Reset()
    {
        Array.Clear(_keys, 0, _keys.Length);
        _codeSize = MinCodeSize + 1;
        _next = FirstFree;
    }

    private void Emit(int code)
    {
        _bitBuffer |= code << _bitCount;
        _bitCount += _codeSize;
        while (_bitCount >= 8)
        {
            PutByte(_bitBuffer & 0xFF);
            _bitBuffer >>= 8;
            _bitCount -= 8;
        }
    }

    private void PutByte(int b)
    {
        _block[++_blockLength] = (byte)b;
        if (_blockLength == 255) FlushBlock();
    }

    private void FlushBlock()
    {
        if (_blockLength == 0) return;
        _block[0] = (byte)_blockLength;
        _out.Write(_block, 0, _blockLength + 1);
        _blockLength = 0;
    }
}
