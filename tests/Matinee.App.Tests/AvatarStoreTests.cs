using Avalonia.Headless.XUnit;
using Matinee.App.Features.Profiles;
using Matinee.Core.Account;
using SkiaSharp;

namespace Matinee.App.Tests;

public sealed class AvatarStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly List<(string Area, Exception Error)> _logged = [];
    private static readonly string Profile = Guid.NewGuid().ToString("N");

    public void Dispose() => _dir.Dispose();

    private AvatarStore Create() => new(new ProfileStore(_dir.Path), (area, e) => _logged.Add((area, e)));

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(256, 256);
        bitmap.Erase(SKColors.Teal);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private string Folder => Path.Combine(_dir.Path, "profiles", Profile);

    [Fact]
    public void SaveWritesANewNameEachTime()
    {
        var store = Create();

        var first = store.Save(Profile, Png());
        var second = store.Save(Profile, Png());

        Assert.NotEqual(first, second);
        Assert.True(AvatarFiles.IsValid(first));
        Assert.True(File.Exists(Path.Combine(Folder, first)));
        Assert.True(File.Exists(Path.Combine(Folder, second)));
    }

    [AvaloniaFact]
    public void LoadCachesByName()
    {
        var store = Create();
        var name = store.Save(Profile, Png());

        var first = store.Load(Profile, name);

        Assert.NotNull(first);
        Assert.Same(first, store.Load(Profile, name));
    }

    [AvaloniaFact]
    public void MissingFileLoadsNullAndLogsOnce()
    {
        var store = Create();
        var name = AvatarFiles.NewName();

        Assert.Null(store.Load(Profile, name));
        Assert.Null(store.Load(Profile, name));
        Assert.Single(_logged);
    }

    [Fact]
    public void NoNameLoadsNull() => Assert.Null(Create().Load(Profile, null));

    [Fact]
    public void DeleteRemovesTheFile()
    {
        var store = Create();
        var name = store.Save(Profile, Png());

        store.Delete(Profile, name);

        Assert.False(File.Exists(Path.Combine(Folder, name)));
    }

    [Fact]
    public void DeleteIgnoresInvalidNames()
    {
        var store = Create();
        store.Save(Profile, Png());
        var sentinel = Path.Combine(_dir.Path, "profiles", "x.png");
        File.WriteAllText(sentinel, "keep");

        store.Delete(Profile, "..\\x.png");

        Assert.True(File.Exists(sentinel));
    }

    [Fact]
    public void DeleteProfileRemovesTheFolder()
    {
        var store = Create();
        store.Save(Profile, Png());

        store.DeleteProfile(Profile);

        Assert.False(Directory.Exists(Folder));
    }
}
