# Creates the self-signed code-signing certificate used to sign the BeaconFix MSIX.
# It writes the PFX/CER without touching the Windows certificate store, so it works
# in restricted/CI environments; install-widget.ps1 trusts the CER on the target machine.
param(
    [string]$PfxPath = '',
    [string]$CerPath = '',
    [string]$Password = 'beaconfix-dev'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $PfxPath) { $PfxPath = Join-Path $root 'dist\windows-widget\BeaconFix.Widget.pfx' }
if (-not $CerPath) { $CerPath = Join-Path $root 'dist\windows-widget\BeaconFix.Widget.cer' }

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

public static class DevCert
{
    public static void Create(string pfxPath, string cerPath, string password)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Falcon Technix", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var eku = new OidCollection { new Oid("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        using var cert = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddYears(5));
        Directory.CreateDirectory(Path.GetDirectoryName(pfxPath)!);
        File.WriteAllBytes(pfxPath, cert.Export(X509ContentType.Pfx, password));
        File.WriteAllBytes(cerPath, cert.Export(X509ContentType.Cert));
    }
}
'@

[DevCert]::Create($PfxPath, $CerPath, $Password)
Write-Host "Wrote $PfxPath and $CerPath"
