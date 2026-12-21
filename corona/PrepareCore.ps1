param([Parameter(Mandatory)][string]$Build)

$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\src\Unlocker.cs'
$code = [IO.File]::ReadAllText($source).Replace("`r`n", "`n")
if ($code.Contains('static byte[] MakeParticleExpiryStub(')) {
    # The 1.9.5 backport already clamps the clock at startup.
    return $source
}

# Keep the upstream checkout pristine. Only the disposable build copy uses
# the RA3 startup guard; upstream owns the clock, slack, shader and timing.
$original = @'
            var s = new Asm(stub);
            s.E(0xA1); s.D(pfxCull.Time); s.E(0x2D); s.D((uint)Math.Ceiling(PfxSlack(fps) * 1000 / 30)); s.E(0xC3);
            Write(proc, stub, s.Done(0x10));
'@
$original = $original.Replace("`r`n", "`n")
$guarded = '            Write(proc, stub, MakeParticleExpiryStub(stub, pfxCull.Time, (uint)Math.Ceiling(PfxSlack(fps) * 1000 / 30)));'
foreach ($anchor in @('static class Program', $original)) {
    if ($code.IndexOf($anchor, [StringComparison]::Ordinal) -lt 0 -or
        $code.IndexOf($anchor, [StringComparison]::Ordinal) -ne $code.LastIndexOf($anchor, [StringComparison]::Ordinal)) {
        throw 'Upstream particle timing changed. Review the RA3 startup guard before building.'
    }
}
$prepared = Join-Path $Build 'Unlocker.cs'
$code = $code.Replace('static class Program', 'static partial class Program').Replace($original, $guarded)
[IO.File]::WriteAllText($prepared, $code, [Text.UTF8Encoding]::new($true))
@($prepared, (Join-Path $PSScriptRoot 'ParticleClock.cs'))
