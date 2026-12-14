using Behind.Common.Security;
using System.Security.Cryptography;

namespace Behind.Tests;

public sealed class CertificateFilePermissionsTests
{
    [Fact]
    public void NewCredentialFileAndDirectoryAllowOnlyOwnerOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "secret.json");
        try
        {
            path.WriteNewFile([1, 2, 3]);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(directory));
            Assert.Single(Directory.GetFiles(directory));
            Assert.Throws<IOException>(() => path.WriteNewFile([4]));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void DirectCredentialWritesUsePrivatePermissionsAndDoNotCreateTemporaryFiles()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "secret.json");
        try
        {
            path.WriteFileDirect([1, 2, 3], false);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Single(Directory.GetFiles(directory));
            Assert.Throws<IOException>(() => path.WriteFileDirect([4], false));
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            path.WriteFileDirect([4], true);
            Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void LoadOrCreateCertificate_CreatesThenLoadsTheCertificateFile()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");
        try
        {
            using var created = path.LoadOrCreateCertificate("secret");
            Assert.Equal("CN=Behind DataProtection", created.Subject);
            Assert.True(File.Exists(path));
            var original = File.ReadAllBytes(path);

            using var loaded = path.LoadOrCreateCertificate("secret");

            Assert.Equal(created.Thumbprint, loaded.Thumbprint);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void LoadOrCreateCertificate_DoesNotReplaceAnExistingMalformedFile()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");
        byte[] malformed = [1, 2, 3];
        try
        {
            path.WriteNewFile(malformed);

            Assert.Throws<CryptographicException>(() => path.LoadOrCreateCertificate("secret"));
            Assert.Equal(malformed, File.ReadAllBytes(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void LoadOrCreateCertificate_NullPathThrows()
    {
        Assert.Throws<ArgumentNullException>(() => ((string)null!).LoadOrCreateCertificate("secret"));
    }

    [Fact]
    public void LoadCertificate_MissingFileDoesNotCreateIt()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");

        try
        {
            Assert.Throws<CryptographicException>(() => path.LoadCertificate("secret"));
            Assert.False(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void WriteNewFile_NullContentCreatesEmptyFileWithoutTemporaryFiles()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");
        try
        {
            path.WriteNewFile(null!);
            Assert.Empty(File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void EnsureDirectory_CreatesTheRequestedDirectoryAndReturnsItsPath()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}", "nested");
        try
        {
            Assert.Equal(directory, directory.EnsureDirectory());
            Assert.True(Directory.Exists(directory));

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(directory));
            }
        }
        finally
        {
            var parent = Path.GetDirectoryName(directory)!;
            if (Directory.Exists(parent))
            {
                Directory.Delete(parent, true);
            }
        }
    }

    [Fact]
    public void LoadOrCreateCertificate_EmptyFileIsNotReplaced()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");
        try
        {
            path.WriteNewFile([]);

            Assert.Throws<CryptographicException>(() => path.LoadOrCreateCertificate("secret"));
            Assert.Empty(File.ReadAllBytes(path));
            Assert.Equal([path], Directory.GetFiles(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void LoadOrCreateCertificate_WrongPasswordDoesNotOverwriteTheExistingCertificate()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "certificate.pfx");
        try
        {
            path.CreateCertificateFile("secret");
            var original = File.ReadAllBytes(path);

            Assert.Throws<CryptographicException>(() => path.LoadOrCreateCertificate("wrong"));
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void CreateCertificateFileDirect_RespectsOverwriteAndProducesLoadableCertificate()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "nested", "certificate.pfx");
        try
        {
            path.CreateCertificateFileDirect("secret", false);
            using var original = path.LoadCertificate("secret");
            var bytes = File.ReadAllBytes(path);
            Assert.Throws<IOException>(() => path.CreateCertificateFileDirect("secret", false));
            Assert.Equal(bytes, File.ReadAllBytes(path));

            path.CreateCertificateFileDirect("new-secret", true);
            using var replacement = path.LoadCertificate("new-secret");
            Assert.NotEqual(original.Thumbprint, replacement.Thumbprint);
            Assert.Throws<CryptographicException>(() => path.LoadCertificate("secret"));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

    }

    [Fact]
    public void WriteNewFile_WhenDestinationExistsPreservesItAndCleansUpTemporaryFile()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "nested", "credential");
        try
        {
            path.WriteNewFile([1, 2]);
            Assert.Throws<IOException>(() => path.WriteNewFile([3]));
            Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(path));
            Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }

    }

    [Fact]
    public void WriteNewFile_WhenDestinationIsDirectoryCleansUpTemporaryFile()
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var destination = Path.Combine(directory, "credential");
        try
        {
            Directory.CreateDirectory(destination);

            Assert.ThrowsAny<IOException>(() => destination.WriteNewFile([1]));

            Assert.True(Directory.Exists(destination));
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteFileDirect_WhenDestinationIsDirectoryPreservesIt(bool overwrite)
    {
        var directory = Path.Combine(Directory.GetCurrentDirectory(), $"certificate-test-{Guid.NewGuid():N}");
        var destination = Path.Combine(directory, "credential");
        try
        {
            Directory.CreateDirectory(destination);

            var exception = Record.Exception(() => destination.WriteFileDirect([1], overwrite));
            Assert.True(exception is IOException or UnauthorizedAccessException);

            Assert.True(Directory.Exists(destination));
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
