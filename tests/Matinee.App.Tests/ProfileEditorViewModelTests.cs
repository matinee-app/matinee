using Avalonia.Headless.XUnit;
using Matinee.App.Features.Profiles;
using SkiaSharp;

namespace Matinee.App.Tests;

public sealed class ProfileEditorViewModelTests
{
    private readonly FakeProfiles _profiles = new();
    private int _closed;

    private ProfileEditorViewModel New() => new(_profiles, null, () => _closed++);
    private ProfileEditorViewModel Edit(ProfileEntry entry) => new(_profiles, entry, () => _closed++);

    private static byte[] Png(int width = 300, int height = 200)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Orange);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void NewProfileStartsOnTheDefaultColor()
    {
        var editor = New(); // blue and terracotta are taken
        Assert.Equal("teal", editor.SelectedColor);
        Assert.Equal(11, editor.Colors.Count);
        Assert.Equal(["teal"], editor.Colors.Where(c => c.IsSelected).Select(c => c.Key));
    }

    [Fact]
    public void PickingASwatchSelectsIt()
    {
        var editor = Edit(FakeProfiles.Jill);
        Assert.Equal("terracotta", editor.SelectedColor);

        editor.SelectColorCommand.Execute(editor.Colors.Single(c => c.Key == "plum"));

        Assert.Equal("plum", editor.SelectedColor);
        Assert.Equal(["plum"], editor.Colors.Where(c => c.IsSelected).Select(c => c.Key));
    }

    [Fact]
    public async Task EmptyNameIsRefused()
    {
        var editor = New();
        editor.Name = "   ";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Enter a name", editor.NameError);
        Assert.Empty(_profiles.Created);
        Assert.Equal(0, _closed);
    }

    [Fact]
    public async Task DuplicateNameIsRefused()
    {
        var editor = New();
        editor.Name = "Jill";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Another profile is already called Jill", editor.NameError);
    }

    [Fact]
    public async Task TypingClearsTheNameError()
    {
        var editor = New();
        await editor.SaveCommand.ExecuteAsync(null);
        editor.Name = "K";
        Assert.Null(editor.NameError);
    }

    [Fact]
    public async Task SaveCreatesWithTheTrimmedNameAndCloses()
    {
        var editor = New();
        editor.Name = " Kids ";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("Kids", "teal"), (_profiles.Created.Single().Name, _profiles.Created.Single().Color));
        Assert.IsType<PictureChange.Keep>(_profiles.Created.Single().Picture);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public async Task UntouchedEditKeepsThePicture()
    {
        var editor = Edit(FakeProfiles.Jill);
        await editor.SaveCommand.ExecuteAsync(null);
        Assert.Equal(("p-jill", "Jill"), (_profiles.Updated.Single().Id, _profiles.Updated.Single().Name));
        Assert.IsType<PictureChange.Keep>(_profiles.Updated.Single().Picture);
    }

    [AvaloniaFact]
    public async Task ChoosingAPictureShowsItAndSaveReplaces()
    {
        _profiles.FilePicker = new FakeFilePicker(Png());
        var editor = Edit(FakeProfiles.Jill);

        await editor.ChoosePictureCommand.ExecuteAsync(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(editor.HasPicture);
        Assert.NotNull(editor.Preview);
        var replace = Assert.IsType<PictureChange.Replace>(_profiles.Updated.Single().Picture);
        Assert.Equal((256, 256), SizeOf(replace.Png));
    }

    [AvaloniaFact]
    public async Task UnreadablePictureShowsTheMessageAndKeepsTheOldOne()
    {
        _profiles.FilePicker = new FakeFilePicker(Png());
        var editor = Edit(FakeProfiles.Jill);
        await editor.ChoosePictureCommand.ExecuteAsync(null);
        var before = editor.Preview;

        _profiles.FilePicker = new FakeFilePicker([1, 2, 3, 4]);
        await editor.ChoosePictureCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file.", editor.PictureError);
        Assert.Same(before, editor.Preview);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task APictureFileThatCantBeReadShowsThePictureError(Type error)
    {
        var editor = Edit(FakeProfiles.Jill);
        _profiles.FilePicker = new FailingFilePicker((Exception)Activator.CreateInstance(error)!);

        await editor.ChoosePictureCommand.ExecuteAsync(null);

        Assert.Equal("Couldn't open that picture. Try a PNG, JPEG, WebP or BMP file.", editor.PictureError);
        Assert.False(editor.HasPicture);
    }

    [Fact]
    public async Task CancelledFilePickerChangesNothing()
    {
        _profiles.FilePicker = new FakeFilePicker(null);
        var editor = Edit(FakeProfiles.Jill);

        await editor.ChoosePictureCommand.ExecuteAsync(null);

        Assert.False(editor.HasPicture);
        Assert.Null(editor.PictureError);
    }

    [AvaloniaFact]
    public async Task RemovePictureThenSaveRemoves()
    {
        _profiles.FilePicker = new FakeFilePicker(Png());
        var editor = Edit(FakeProfiles.Jill);
        await editor.ChoosePictureCommand.ExecuteAsync(null);

        editor.RemovePictureCommand.Execute(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.False(editor.HasPicture);
        Assert.Null(editor.Preview);
        Assert.IsType<PictureChange.Remove>(_profiles.Updated.Single().Picture);
    }

    [Fact]
    public void CancelClosesAndWritesNothing()
    {
        var editor = Edit(FakeProfiles.Jill);
        editor.Name = "Other";

        editor.CancelCommand.Execute(null);

        Assert.Equal(1, _closed);
        Assert.Empty(_profiles.Updated);
    }

    [Fact]
    public void TheCurrentProfileCantBeRemoved()
    {
        var editor = Edit(FakeProfiles.Mate);
        Assert.False(editor.CanRemove);
        Assert.True(editor.ShowsRemoveNote);
        Assert.False(editor.RemoveProfileCommand.CanExecute(null));
    }

    [Fact]
    public void ANewProfileHasNoRemove()
    {
        var editor = New();
        Assert.False(editor.CanRemove);
        Assert.False(editor.ShowsRemoveNote);
    }

    [Fact]
    public async Task RemoveAsksFirst()
    {
        var editor = Edit(FakeProfiles.Jill);

        await editor.RemoveProfileCommand.ExecuteAsync(null);

        Assert.Equal(("Remove Jill?", "This signs Jill out of every server and forgets Jill's choices on this PC.", "Remove"),
            _profiles.Asked.Single());
        Assert.Equal(["p-jill"], _profiles.Removed);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public async Task RemoveCancelledDoesNothing()
    {
        _profiles.ConfirmAnswer = false;
        var editor = Edit(FakeProfiles.Jill);

        await editor.RemoveProfileCommand.ExecuteAsync(null);

        Assert.Empty(_profiles.Removed);
        Assert.Equal(0, _closed);
    }

    private static (int, int) SizeOf(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return (bitmap.Width, bitmap.Height);
    }

    private static bool IsDisposed(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        try
        {
            return bitmap.PixelSize.Width < 0;
        }
        catch (Exception e) when (e is ObjectDisposedException or NullReferenceException)
        {
            return true;
        }
    }

    [AvaloniaTheory]
    [InlineData("choose")]
    [InlineData("remove")]
    public async Task APickedPictureIsDisposedOnceItIsReplaced(string next)
    {
        var editor = New();
        _profiles.FilePicker = new FakeFilePicker(Png());
        await editor.ChoosePictureCommand.ExecuteAsync(null);
        var picked = editor.Preview!;
        Assert.False(IsDisposed(picked));

        if (next == "choose") await editor.ChoosePictureCommand.ExecuteAsync(null);
        else editor.RemovePictureCommand.Execute(null);

        Assert.True(IsDisposed(picked));
        Assert.NotSame(picked, editor.Preview);
    }

    /// <summary>The profile's saved picture belongs to the store, which shows it elsewhere too.</summary>
    [AvaloniaFact]
    public async Task TheSavedPictureIsNotDisposed()
    {
        using var saved = AvatarPictures.Decode(Png());
        _profiles.Pictures[FakeProfiles.Jill.Id] = saved;
        var editor = Edit(FakeProfiles.Jill);
        Assert.Same(saved, editor.Preview);

        _profiles.FilePicker = new FakeFilePicker(Png());
        await editor.ChoosePictureCommand.ExecuteAsync(null);

        Assert.False(IsDisposed(saved));
    }
}
