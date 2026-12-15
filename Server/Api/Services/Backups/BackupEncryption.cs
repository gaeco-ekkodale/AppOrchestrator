// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Gaeco.AppOrchestrator.Api.Services.Backups;

/// <summary>
/// Encrypts an exported backup with a password. Secrets are never in a backup, but the data
/// itself can be confidential.
///
/// Format: <c>AOBK</c>, version, salt, PBKDF2 iterations, nonce prefix, then chunks of up to
/// 1 MiB, each AES-256-GCM sealed with its index in the nonce. A last empty chunk marks the
/// end, so a cut-off file is detected instead of read as complete.
/// </summary>
public static class BackupEncryption
{
    private static readonly byte[] Magic = "AOBK"u8.ToArray();
    private const byte Version = 1;
    private const int Iterations = 600_000;
    private const int ChunkSize = 1024 * 1024;
    private const int TagSize = 16;

    public static async Task<bool> IsEncryptedAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var head = new byte[Magic.Length];
        return await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct) == head.Length
               && head.AsSpan().SequenceEqual(Magic);
    }

    public static async Task EncryptAsync(Stream input, Stream output, string password, CancellationToken ct)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var noncePrefix = RandomNumberGenerator.GetBytes(8);
        using var aes = new AesGcm(DeriveKey(password, salt, Iterations), TagSize);

        await output.WriteAsync(Magic, ct);
        output.WriteByte(Version);
        await output.WriteAsync(salt, ct);
        await output.WriteAsync(Int32(Iterations), ct);
        await output.WriteAsync(noncePrefix, ct);

        var plain = new byte[ChunkSize];
        var cipher = new byte[ChunkSize];
        var tag = new byte[TagSize];
        uint index = 0;

        while (true)
        {
            var read = await input.ReadAtLeastAsync(plain, ChunkSize, throwOnEndOfStream: false, ct);
            var last = read == 0;

            aes.Encrypt(Nonce(noncePrefix, index), plain.AsSpan(0, read), cipher.AsSpan(0, read), tag, Aad(index, last));
            await output.WriteAsync(Int32(read), ct);
            await output.WriteAsync(cipher.AsMemory(0, read), ct);
            await output.WriteAsync(tag, ct);

            if (last) break;
            index++;
        }
    }

    /// <exception cref="InvalidDataException">Wrong password, or the file is damaged or incomplete.</exception>
    public static async Task DecryptAsync(Stream input, Stream output, string password, CancellationToken ct)
    {
        var header = new byte[Magic.Length + 1 + 16 + 4 + 8];
        await ReadExactlyAsync(input, header, ct);
        if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic) || header[Magic.Length] != Version)
            throw new InvalidDataException("This is not an encrypted backup export.");

        var salt = header.AsSpan(Magic.Length + 1, 16).ToArray();
        var iterations = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(Magic.Length + 17, 4));
        var noncePrefix = header.AsSpan(Magic.Length + 21, 8).ToArray();
        using var aes = new AesGcm(DeriveKey(password, salt, iterations), TagSize);

        var lengthBuffer = new byte[4];
        var cipher = new byte[ChunkSize];
        var plain = new byte[ChunkSize];
        var tag = new byte[TagSize];
        uint index = 0;

        while (true)
        {
            await ReadExactlyAsync(input, lengthBuffer, ct);
            var length = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);
            if (length is < 0 or > ChunkSize)
                throw new InvalidDataException("The encrypted backup export is damaged.");

            await ReadExactlyAsync(input, cipher.AsMemory(0, length), ct);
            await ReadExactlyAsync(input, tag, ct);

            var last = length == 0;
            try
            {
                aes.Decrypt(Nonce(noncePrefix, index), cipher.AsSpan(0, length), tag, plain.AsSpan(0, length), Aad(index, last));
            }
            catch (AuthenticationTagMismatchException)
            {
                throw new InvalidDataException("Wrong password, or the backup export is damaged.");
            }

            if (last) return;

            await output.WriteAsync(plain.AsMemory(0, length), ct);
            index++;
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Nonce(byte[] prefix, uint index)
    {
        var nonce = new byte[12];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
        return nonce;
    }

    private static byte[] Aad(uint index, bool last)
    {
        var aad = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(aad, index);
        aad[4] = last ? (byte)1 : (byte)0;
        return aad;
    }

    private static byte[] Int32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        return bytes;
    }

    private static async Task ReadExactlyAsync(Stream input, Memory<byte> buffer, CancellationToken ct)
    {
        try
        {
            await input.ReadExactlyAsync(buffer, ct);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The backup export is incomplete.");
        }
    }
}
