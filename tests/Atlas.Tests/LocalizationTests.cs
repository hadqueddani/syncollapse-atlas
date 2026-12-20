using Atlas.Desktop;

namespace Atlas.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void LocalizedErrorsKeepSpecificRemediesAndNativeMessages()
    {
        var en=new Words(false);
        var es=new Words(true);
        var missing=new FileNotFoundException("Matching Unity Editor not found.");
        Assert.Equal(missing.Message,en.Error(missing));
        Assert.Contains("versión exacta",es.Error(missing));
        Assert.Contains("nombre nuevo",es.Error(new IOException("The destination already exists.")));
        Assert.Contains("respaldo completo",es.Error(new InvalidOperationException("Create a verified full backup in this folder before starting an incremental backup.")));
        Assert.Contains("credenciales",es.Error(new Atlas.VersionControl.GitFailure("Git authentication failed. Check your external credential manager.",128)));
        Assert.Contains("antes de mover",es.Error(new IOException("Close Unity before moving generated files.")));
        Assert.Equal("Detalle del sistema",es.Error(new IOException("Detalle del sistema")));
        Assert.Equal("1 archivo",es.FileQuantity(1));
        Assert.Equal("2 files",en.FileQuantity(2));
    }
}
