using System.Buffers.Binary;
using System.Diagnostics;
using LiveMaker.Core.Archive;
using LiveMaker.Core.Text;
using LiveMaker.Tests.TestSupport;

namespace LiveMaker.Tests.Archive;

public sealed class VfArchiveTests(ITestOutputHelper output)
{
    [Fact]
    public void SyntheticExeAndDatMatchTheirLooseFiles()
    {
        using var exe = VfArchive.Open(TestResources.FixturePath("game.exe"));
        using var dat = VfArchive.Open(TestResources.FixturePath("game.dat"));
        Assert.True(exe.IsExecutable);
        Assert.False(dat.IsExecutable);
        Assert.Equal(5, exe.Entries.Count);
        foreach (var entry in exe.Entries)
        {
            Assert.Equal(File.ReadAllBytes(TestResources.FixturePath(entry.Name)), exe.Read(entry, verifyChecksum: true));
            Assert.Equal(exe.Read(entry), dat.Read(entry.Name, verifyChecksum: true));
            Assert.Equal(entry.Name, LmEncoding.Cp932.GetString(entry.RawNameBytes.Span));
        }
        Assert.Equal("bg.gal", exe.GetEntry(".\\BG.GAL").Name);
    }

    [Fact]
    public void ScrambleMatchesIndependentFixture()
    {
        var encrypted = File.ReadAllBytes(TestResources.FixturePath("scrambled.bin"));
        var plain = File.ReadAllBytes(TestResources.FixturePath("scrambled.plain"));
        Assert.Equal(plain, TScramble.Decrypt(encrypted));
        Assert.Equal(encrypted, TScramble.Encrypt(plain,
            BinaryPrimitives.ReadInt32LittleEndian(encrypted), BinaryPrimitives.ReadUInt32LittleEndian(encrypted.AsSpan(4))));
        Assert.Equal("abc"u8.ToArray(), TScramble.Decrypt("abc"u8));
        Assert.Throws<InvalidDataException>(() => TScramble.Decrypt(new byte[8]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(77)]
    [InlineData(1024)]
    public void ScrambleHandlesEmptyAndPartialBlocks(int length)
    {
        var data = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();
        foreach (var seed in new uint[] { 0, 1, 0xF8EA, uint.MaxValue })
        {
            Assert.Equal(data, TScramble.Decrypt(TScramble.Encrypt(data, 7, seed)));
        }
    }

    [Theory]
    [InlineData(100u)]
    [InlineData(101u)]
    [InlineData(102u)]
    [InlineData(103u)]
    public void WriterSupportsVersionsAndAllCompressionMethods(uint version)
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("all.dat");
        var data = Enumerable.Range(0, 1003).Select(i => (byte)(i % 17)).ToArray();
        using (var writer = new VfWriter(path, new VfWriterOptions { Version = version }))
        {
            foreach (var method in Enum.GetValues<VfCompressionMethod>())
            {
                writer.Add($"日本語\\{method}.bin", data, method, 0x12345678, chunkSize: 11, seed: 987);
            }
            writer.Add("empty", [], VfCompressionMethod.None);
            writer.Write();
        }
        using var archive = VfArchive.Open(path);
        Assert.Equal(version, archive.Version);
        Assert.Equal(5, archive.Entries.Count);
        Assert.Empty(archive.Read("empty", verifyChecksum: true));
        foreach (var entry in archive.Entries.Take(4))
        {
            Assert.Equal(0x12345678u, entry.Unknown);
            Assert.Equal(data, archive.Read(entry, verifyChecksum: true));
            Assert.Equal(data.Length, entry.UncompressedSize);
        }
    }

    [Theory]
    [InlineData("game.ext")]
    [InlineData("game.dat")]
    public void WriterCreatesCrossBoundaryVolumes(string fileName)
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File(fileName);
        var data = Enumerable.Range(0, 997).Select(i => (byte)i).ToArray();
        using (var writer = new VfWriter(path, new VfWriterOptions { Split = true, VolumeSize = 128 }))
        {
            writer.Add("a.bin", data, VfCompressionMethod.None);
            writer.Add("b.bin", data, VfCompressionMethod.Encrypted, chunkSize: 13);
            writer.Write();
        }
        using var archive = VfArchive.Open(path, volumeSize: 128);
        Assert.True(archive.IsSplit);
        Assert.True(archive.VolumePaths.Count > 2);
        Assert.Equal(128, new FileInfo(archive.VolumePaths[0]).Length);
        Assert.Equal(data, archive.Read("a.bin", verifyChecksum: true));
        Assert.Equal(data, archive.Read("b.bin", verifyChecksum: true));
        Assert.Equal(fileName.EndsWith("ext", StringComparison.Ordinal) ? VfSourceKind.SplitIndex : VfSourceKind.SplitData, archive.SourceKind);
    }

    [Fact]
    public void SplitIndexOffsetsPreserveHighWordsWithEitherKeySign()
    {
        long[] positions = [0, 0xFFFF_FFFE, 0x1_0000_0002, 0x3_D8CB_4C34];
        byte[] table = Convert.FromHexString("39EED67500000000A86AF63CFFFFFFFFE5D806450100000088663216FCFFFFFF");
        var encoder = new VfObfuscator();
        var decoder = new VfObfuscator();
        for (int i = 0; i < positions.Length; i++)
        {
            long stored = BinaryPrimitives.ReadInt64LittleEndian(table.AsSpan(8 * i));
            Assert.Equal(stored, encoder.TransformOffset(positions[i], 102));
            Assert.Equal(positions[i], decoder.TransformOffset(stored, 102));
        }
    }

    [Theory]
    [InlineData("zero.dat")]
    [InlineData("zero.ext")]
    public void EmptyArchiveIsValid(string fileName)
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File(fileName);
        using (var writer = new VfWriter(path)) { writer.Write(); }
        using var archive = VfArchive.Open(path);
        Assert.Empty(archive.Entries);
    }

    [Fact]
    public void WriterAppendsArchiveToRuntimeStub()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var prefix = directory.File("runtime.bin");
        File.WriteAllBytes(prefix, [.. "MZ"u8, .. new byte[119]]);
        var path = directory.File("new.exe");
        using (var writer = new VfWriter(path, new VfWriterOptions { ExecutablePrefixPath = prefix }))
        {
            writer.Add("file", "payload"u8);
            writer.Write();
        }
        using var archive = VfArchive.Open(path);
        Assert.Equal(121, archive.ArchiveOffset);
        Assert.True(archive.HasTrailer);
        Assert.Equal("payload"u8.ToArray(), archive.Read("file", verifyChecksum: true));
    }

    [Fact]
    public void CorruptDirectoryAndDataFailDeterministically()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("bad.dat");
        File.WriteAllBytes(path, "vf"u8.ToArray());
        Assert.Throws<EndOfStreamException>(() => VfArchive.Open(path));
        var data = File.ReadAllBytes(TestResources.FixturePath("game.dat"));
        File.WriteAllBytes(path, data[..^30]);
        Assert.Throws<InvalidDataException>(() => VfArchive.Open(path));
        data[6] = 255;
        data[7] = 255;
        data[8] = 255;
        data[9] = 255;
        File.WriteAllBytes(path, data);
        Assert.Throws<InvalidDataException>(() => VfArchive.Open(path));
    }

    [Fact]
    public void ChecksumsDistinguishStoredAndDecodedData()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("checksums.dat");
        using (var writer = new VfWriter(path))
        {
            writer.Add("raw-checksum", "content"u8, VfCompressionMethod.EncryptedZlib, encryptionFlag: 0);
            writer.Add("decoded-checksum", "content"u8, VfCompressionMethod.EncryptedZlib, encryptionFlag: 1);
            writer.Write();
        }
        using (var archive = VfArchive.Open(path))
        {
            var raw = archive.GetEntry("raw-checksum");
            var decoded = archive.GetEntry("decoded-checksum");
            Assert.Equal(VfChecksum.Compute(archive.ReadRaw(raw)), raw.Checksum);
            Assert.Equal(VfChecksum.Compute("content"u8), decoded.Checksum);
            Assert.Equal(archive.Read(raw, verifyChecksum: true), archive.Read(decoded, verifyChecksum: true));
        }
        var bytes = File.ReadAllBytes(path);
        // Corrupt the first checksum, leaving the compressed streams intact.
        var headerSize = 18 + 22 * 2 + "raw-checksum".Length + "decoded-checksum".Length;
        bytes[headerSize - 10] ^= 1;
        File.WriteAllBytes(path, bytes);
        using var corrupt = VfArchive.Open(path);
        Assert.Throws<InvalidDataException>(() => corrupt.Read("raw-checksum", verifyChecksum: true));
    }

    [Fact]
    public void MissingSplitVolumeIsReportedAndWriterDoesNotOverwrite()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("parts.ext");
        using (var writer = new VfWriter(path, new VfWriterOptions { VolumeSize = 32 }))
        {
            writer.Add("entry", new byte[77], VfCompressionMethod.None);
            writer.Write();
        }
        File.Delete(directory.File("parts.001"));
        Assert.Throws<FileNotFoundException>(() => VfArchive.Open(path, volumeSize: 32));
        var original = File.ReadAllBytes(path);
        using (var writer = new VfWriter(path))
        {
            Assert.Throws<IOException>(writer.Write);
        }
        Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public void StandalonePayloadEndingInLvIsNotMistakenForATrailer()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("tail.dat");
        using (var writer = new VfWriter(path))
        {
            writer.Add("entry", [0, 0, 0, 0, (byte)'l', (byte)'v'], VfCompressionMethod.None);
            writer.Write();
        }
        using var archive = VfArchive.Open(path);
        Assert.False(archive.HasTrailer);
    }

    [Fact]
    public void ExplicitGbkNamesAndRawNameBytesArePreserved()
    {
        using var directory = new ArchiveTemporaryDirectory();
        var path = directory.File("gbk.dat");
        var encoding = new LmEncoding("gbk").GameEncoding;
        using (var writer = new VfWriter(path, new VfWriterOptions { NameEncoding = encoding }))
        {
            writer.Add("汉语.txt", "content"u8);
            writer.Write();
        }
        using var archive = VfArchive.Open(path, encoding);
        var entry = Assert.Single(archive.Entries);
        Assert.Equal("汉语.txt", entry.Name);
        Assert.Equal(encoding.GetBytes(entry.Name), entry.RawNameBytes.ToArray());
        Assert.Equal("content"u8.ToArray(), archive.Read(entry, verifyChecksum: true));
    }

    [Fact]
    public void SampleArchiveMatchesEveryPylivemakerFile()
    {
        using var archive = VfArchive.Open(TestResources.SampleGameDirectory);
        var expectedDirectory = TestResources.SampleExtractDirectory;
        Assert.Equal(102u, archive.Version);
        Assert.Equal(2875, archive.Entries.Count);
        Assert.Equal(2484, archive.Entries.Count(entry => entry.CompressionMethod == VfCompressionMethod.Encrypted));
        Assert.Equal(391, archive.Entries.Count(entry => entry.CompressionMethod == VfCompressionMethod.EncryptedZlib));
        Assert.All(archive.Entries, entry => Assert.True(entry.IsEncrypted));
        var watch = Stopwatch.StartNew();
        long bytes = 0;
        foreach (var entry in archive.Entries)
        {
            var actual = archive.Read(entry, verifyChecksum: true);
            var expected = File.ReadAllBytes(GamePath.GetContainedPath(expectedDirectory, entry.Name));
            Assert.True(actual.AsSpan().SequenceEqual(expected), $"Different decoded bytes: {entry.Name}");
            bytes += actual.Length;
        }
        output.WriteLine($"Compared {archive.Entries.Count} entries, {bytes} decoded bytes in {watch.Elapsed.TotalSeconds:F3} s.");
        Assert.StartsWith("is108", System.Text.Encoding.ASCII.GetString(archive.Read("INSTALL.DAT")), StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatedSlashPrefixedRecordsDoNotShadowTheActiveScript()
    {
        using var dir = new ArchiveTemporaryDirectory();
        var path = dir.File("game.ext");
        using (var writer = new VfWriter(path))
        {
            writer.Add("_x.lsb", "one"u8);
            writer.Add("!x.lsb", "two"u8);
            writer.Add("x.lsb", "current"u8);
            writer.Write();
        }
        byte[] index = File.ReadAllBytes(path);
        index[14] ^= (byte)('_' ^ '/'); index[24] ^= (byte)('!' ^ '/');
        File.WriteAllBytes(path, index);
        using var files = GameFileSystem.Open(path);
        Assert.Equal(3, files.Archive!.Entries.Count);
        Assert.Equal("x.lsb", Assert.Single(LiveMaker.Core.Vm.VfsScriptSource.EnumeratePaths(files)));
        Assert.Equal("current"u8.ToArray(), files.ReadAllBytes("x.lsb"));
        Assert.Throws<ArgumentException>(() => files.ReadAllBytes("/x.lsb"));
    }

    [Theory]
    [InlineData("RJ01230478", 16, 29281, 1724, 0x3_D8CB4C34L)]
    [InlineData("RJ102113", 2, 6306, 7, 0x4DDD_D579L)]
    public void PatchedDrillGamesResolveRuntimeAndReadAcrossVolumeBoundary(string id, int parts, int rows, int obsolete, long length)
    {
        string root = TestResources.RequireEnvironmentDirectory("LM_DRILL_DIR");
        string exe = Directory.EnumerateFiles(Directory.EnumerateDirectories(root, id + " *").Single(), "*.exe", SearchOption.AllDirectories)
            .Single(p => !Path.GetFileName(p).Equals("Install.exe", StringComparison.OrdinalIgnoreCase));
        using var game = GameFileSystem.Open(exe);
        var archive = game.Archive!;
        Assert.Equal(VfSourceKind.SplitIndex, archive.SourceKind);
        Assert.Equal(parts, archive.VolumePaths.Count);
        Assert.Equal(rows, archive.Entries.Count);
        Assert.Equal(rows - obsolete, archive.ActiveEntries.Count());
        Assert.Equal(length, archive.TotalStoredSize);
        long boundary = (parts == 16 ? 4 : 1) * VfArchive.DefaultVolumeSize;
        var crossing = Assert.Single(archive.Entries, e => e.Offset < boundary && e.Offset + e.StoredSize > boundary);
        Assert.NotEmpty(archive.Read(crossing, verifyChecksum: true));
        Assert.True(game.Exists("ゲームメイン.lsb"));
    }

    [Fact]
    public void ConcurrentReadsDoNotShareASeekPosition()
    {
        using var archive = VfArchive.Open(TestResources.FixturePath("game.exe"));
        var expected = archive.Entries.ToDictionary(entry => entry, entry => archive.Read(entry));
        Parallel.For(0, 100, i =>
        {
            var entry = archive.Entries[i % archive.Entries.Count];
            Assert.Equal(expected[entry], archive.Read(entry, verifyChecksum: true));
        });
    }

    [Fact]
    public void OfficialSaveCanBeRebuiltByteForByte()
    {
        var path = Path.Combine(TestResources.OfficialDirectory, "mes-control", "runimage", "save.dat");
        using var archive = VfArchive.Open(path);
        Assert.Equal(102u, archive.Version);
        Assert.Equal(2, archive.Entries.Count);
        using var directory = new ArchiveTemporaryDirectory();
        var rebuilt = directory.File("save.dat");
        using (var writer = new VfWriter(rebuilt, new VfWriterOptions { Version = archive.Version, IncludeTrailer = archive.HasTrailer }))
        {
            foreach (var entry in archive.Entries)
            {
                Assert.NotEmpty(archive.Read(entry, verifyChecksum: true));
                writer.AddRaw(entry, archive.ReadRaw(entry));
                output.WriteLine($"{entry.Name}: {entry.CompressionMethod}, stored={entry.StoredSize}, plain={entry.UncompressedSize}");
            }
            writer.Write();
        }
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(rebuilt));
    }
}
