rem @ECHO off
forfiles /m *.nupkg /c "cmd /c nuget.exe sign @path -CertificateFingerprint %DIGICERT_CERTIFICATE% -Timestamper http://timestamp.digicert.com -Overwrite"
