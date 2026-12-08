@echo off
rem Recompila los shaders a SPIR-V (los .spv van en el repositorio, quien compila Raven no necesita el compilador).
rem Uso: compilar.cmd [ruta\a\glslang.exe]   (glslang de Khronos: github.com/KhronosGroup/glslang/releases)
set G=%1
if "%G%"=="" set G=glslang
"%G%" -V "%~dp0avatar.vert" -o "%~dp0avatar.vert.spv" || exit /b 1
"%G%" -V "%~dp0avatar.frag" -o "%~dp0avatar.frag.spv" || exit /b 1
echo Shaders compilados.
