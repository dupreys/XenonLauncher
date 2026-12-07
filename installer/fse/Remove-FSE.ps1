# Remove o pacote do Modo Xbox (rodado pelo desinstalador; não precisa de administrador).
Get-AppxPackage -Name "XenonLauncherFSE" -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
