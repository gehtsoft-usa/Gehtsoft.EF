rem @ECHO off
forfiles /m *.nupkg /c "cmd /c smctl sign --simple --keypair-alias %SM_KEYPAIR% --input @path"
