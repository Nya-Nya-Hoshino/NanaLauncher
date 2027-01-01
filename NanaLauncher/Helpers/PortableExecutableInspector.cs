using System.Buffers.Binary;

namespace NanaLauncher.Helpers;

public readonly record struct PortableExecutableInfo(
    ushort Machine,
    bool IsDll,
    bool IsPe32Plus,
    int SizeOfImage)
{
    public bool IsX64 => Machine == 0x8664 && IsPe32Plus;

    public string ArchitectureText => Machine switch
    {
        0x8664 => "x64",
        0x14c => "x86",
        0xaa64 => "ARM64",
        _ => $"0x{Machine:X4}"
    };
}

/// <summary>
/// Header-only PE inspection. The file is never loaded as an executable or assembly.
/// </summary>
public static class PortableExecutableInspector
{
    public static bool TryRead(string? path, out PortableExecutableInfo info, out string error)
    {
        info = default;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "文件不存在。";
            return false;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < 0x40 || stream.Length > 512L * 1024 * 1024)
            {
                error = "文件大小不符合 PE 范围。";
                return false;
            }

            Span<byte> dos = stackalloc byte[0x40];
            if (stream.Read(dos) != dos.Length)
            {
                error = "无法读取 DOS 头。";
                return false;
            }

            if (dos[0] != (byte)'M' || dos[1] != (byte)'Z')
            {
                error = "缺少 MZ 头。";
                return false;
            }

            var peOffset = BinaryPrimitives.ReadInt32LittleEndian(dos[0x3c..]);
            if (peOffset < 0x40 || peOffset > stream.Length - 24)
            {
                error = "e_lfanew 越界。";
                return false;
            }

            stream.Position = peOffset;
            Span<byte> header = stackalloc byte[24];
            if (stream.Read(header) != header.Length)
            {
                error = "无法读取 COFF 头。";
                return false;
            }

            if (header[0] != (byte)'P' || header[1] != (byte)'E' || header[2] != 0 || header[3] != 0)
            {
                error = "缺少 PE 签名。";
                return false;
            }

            var machine = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
            var characteristics = BinaryPrimitives.ReadUInt16LittleEndian(header[22..]);
            var optionalHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(header[20..]);
            if (optionalHeaderSize < 2 || peOffset + 24 + optionalHeaderSize > stream.Length)
            {
                error = "可选头大小无效。";
                return false;
            }

            Span<byte> optionalMagic = stackalloc byte[2];
            stream.Position = peOffset + 24;
            if (stream.Read(optionalMagic) != optionalMagic.Length)
            {
                error = "无法读取可选头。";
                return false;
            }

            var magic = BinaryPrimitives.ReadUInt16LittleEndian(optionalMagic);
            if (magic is not (0x10b or 0x20b))
            {
                error = "可选头魔数无效。";
                return false;
            }

            var isDll = (characteristics & 0x2000) != 0;
            var sizeOfImage = 0;
            if (magic == 0x20b && optionalHeaderSize >= 60)
            {
                Span<byte> imageSize = stackalloc byte[4];
                stream.Position = peOffset + 24 + 56;
                if (stream.Read(imageSize) == imageSize.Length)
                {
                    sizeOfImage = BinaryPrimitives.ReadInt32LittleEndian(imageSize);
                }
            }
            else if (magic == 0x10b && optionalHeaderSize >= 60)
            {
                Span<byte> imageSize = stackalloc byte[4];
                stream.Position = peOffset + 24 + 56;
                if (stream.Read(imageSize) == imageSize.Length)
                {
                    sizeOfImage = BinaryPrimitives.ReadInt32LittleEndian(imageSize);
                }
            }

            info = new PortableExecutableInfo(machine, isDll, magic == 0x20b, sizeOfImage);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool IsX64Dll(string? path, out string error)
    {
        if (!TryRead(path, out var info, out error)) return false;
        if (!info.IsDll)
        {
            error = "文件不是 DLL。";
            return false;
        }

        if (!info.IsX64)
        {
            error = $"需要 x64 DLL，实际为 {info.ArchitectureText}。";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool IsX64Executable(string? path, out string error)
    {
        if (!TryRead(path, out var info, out error)) return false;
        if (info.IsDll)
        {
            error = "目标文件是 DLL，不能作为游戏可执行文件。";
            return false;
        }

        if (!info.IsX64)
        {
            error = $"需要 x64 可执行文件，实际为 {info.ArchitectureText}。";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
