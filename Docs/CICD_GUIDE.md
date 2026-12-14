# Guía de CI/CD para AttendanceSystem

Este documento describe la arquitectura, quality gates y operación del proceso de **Integración Continua (CI)**, **Pruebas de Mutación**, **Seguridad SAST** y **Entrega Continua (CD)** implementado con **GitHub Actions**.

---

## 1. Visión General del Pipeline

El flujo está organizado en cuatro workflows en `.github/workflows/` y mantenimiento automático con Dependabot:

1. **`ci.yml` (Integración Continua & Quality Gate)**: Valida seguridad NuGet (`NuGetAudit`), formato bloqueante (`dotnet format`), compilación Release, suite completa de pruebas en Windows, pruebas relacionales/concurrencia contra PostgreSQL 16 real, y cobertura combinada **≥ 80%**. Además es reutilizable (`workflow_call`) por `release.yml`.
2. **`mutation.yml` (Pruebas de Mutación con Stryker.NET)**: Ejecuta mutación incremental (`--since`) en Pull Requests que toquen `src/Core/**` y mutación completa semanal sobre `Domain` y `Application`.
3. **`codeql.yml` (Seguridad SAST)**: Análisis estático de vulnerabilidades C# con CodeQL en PRs, `main`/`develop` y semanalmente.
4. **`release.yml` (Entrega Continua / Releases)**: Exige el gate completo de `ci.yml` (incluyendo PostgreSQL y cobertura ≥ 80%), valida SemVer y consistencia con `Directory.Build.props`, verifica firmas Authenticode de prerrequisitos, compila el instalador Inno Setup y publica el Release con `SHA256SUMS.txt`.
5. **`.github/dependabot.yml`**: PRs semanales automáticos para actualizar paquetes NuGet y GitHub Actions.

---

## 2. Flujo de Integración Continua (`ci.yml`)

### Disparadores
- `push` a `main`, `develop`, `release/**`, `feature/**`, `fix/**`.
- `pull_request` hacia `main` o `develop`.
- `workflow_dispatch` (manual) y `workflow_call` (invocado por `release.yml`).

### Jobs y Quality Gates
1. **`build-and-test` (`windows-latest`, timeout 25 min)**:
   - SDK fijado vía [global.json](../global.json).
   - **Auditoría NuGet bloqueante**: configurada en [Directory.Build.props](../Directory.Build.props) (`NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=high`, `WarningsAsErrors=NU1903;NU1904`). Cualquier CVE High o Critical (directo o transitivo) detiene el pipeline.
   - **Formato bloqueante**: `dotnet format AttendanceSystem.sln --verify-no-changes --no-restore`.
   - **Compilación Release** y ejecución de todos los proyectos de pruebas (`Domain`, `Application`, `Infrastructure`, `Blazor`, `WPF`, `ZKTeco`, `ZKTeco.Service`) con recolección Coverlet ([tests/coverlet.runsettings](../tests/coverlet.runsettings)).
2. **`postgres-relational-tests` (`ubuntu-latest`, timeout 20 min)**:
   - Levanta PostgreSQL 16 real e instala `postgresql-client-16` (`pg_dump`/`pg_restore`/`psql` v16).
   - Ejecuta `AttendanceSystem.Infrastructure.Tests` con `REQUIRE_POSTGRES_TESTS=true` y recolección Coverlet.
3. **`coverage-quality-gate` (`ubuntu-latest`, timeout 10 min)**:
   - Fusiona los reportes Cobertura de Windows + PostgreSQL usando `dotnet reportgenerator` (instalado vía [dotnet-tools.json](../dotnet-tools.json)).
   - Publica la tabla resumen en el **Job Summary** de GitHub Actions y sube el reporte HTML como artifact.
   - **Bloquea el pipeline si la cobertura combinada de líneas es inferior al 80.0%**.

---

## 3. Pruebas de Mutación (`mutation.yml` + Stryker.NET)

Las configuraciones están en [tests/stryker-domain.json](../tests/stryker-domain.json) y [tests/stryker-application.json](../tests/stryker-application.json):
- **En Pull Requests**: corre en `ubuntu-latest` en modo incremental (`--since:origin/<base_branch>`), mutando únicamente el código modificado en el PR.
- **Semanal / Manual**: corre mutación completa sobre `AttendanceSystem.Domain` y `AttendanceSystem.Application` y sube los reportes HTML como artifacts (30 días de retención).
- **Umbrales**: `high: 80`, `low: 60`, `break: 60` (umbral inicial pensado para subirse progresivamente a 70 → 75 → 80 conforme se eliminen mutantes sobrevivientes).

### Ejecutar Stryker.NET localmente
```bash
dotnet tool restore
# Mutación completa de Domain
(cd tests/AttendanceSystem.Domain.UnitTests && dotnet stryker --config-file ../stryker-domain.json)
# Mutación incremental de Application contra main (rápida antes de abrir un PR)
(cd tests/AttendanceSystem.Application.UnitTests && dotnet stryker --config-file ../stryker-application.json --since:main)
```

---

## 4. Flujo de Releases (`release.yml`)

### Disparadores
- Push de un tag SemVer: `v*.*.*` o `v*.*.*-*` (ej. `v2.3.4`, `v2.4.0-rc.1`).
- Ejecución manual (`workflow_dispatch`) con versión opcional, flag `is_prerelease` y `is_draft`.

### Controles de seguridad e integridad
1. **Gate previo obligatorio (`verify`)**: llama a `ci.yml` completo (Windows + PostgreSQL 16 + cobertura ≥ 80%).
2. **Validación SemVer y consistencia**: valida formato estricto y exige que el tag coincida con `<Version>` en [Directory.Build.props](../Directory.Build.props).
3. **Compilación con versión explícita**: [Prepare-Release.ps1](../Prepare-Release.ps1) inyecta `-Version` en Web (`win-x64`), Desktop WPF (`win-x64`) y Servicio ZKTeco (`win-x86`), verifica archivos críticos y limpia posibles `appsettings.json` locales.
4. **Verificación Authenticode**: [Deploy/Download-Prerequisites.ps1](../Deploy/Download-Prerequisites.ps1) valida la firma digital de EnterpriseDB (`postgresql-installer.exe`) y Microsoft Corporation (`dotnet-hosting.exe`).
5. **Integridad de artefactos**: genera y adjunta `SHA256SUMS.txt` junto con el instalador `.exe` y los paquetes portables `.zip`.

---

## 5. Reglas de Protección de Ramas Recomendadas (GitHub)

En **Settings > Branches > Branch protection rules** para `main` y `develop`:
- ✅ **Require a pull request before merging**
- ✅ **Require status checks to pass before merging**:
  - `Build & Run Tests`
  - `PostgreSQL Relational & Concurrency Tests`
  - `Coverage Quality Gate (>= 80%)`
  - `Analyze (C#)`
  - *(Opcional/progresivo)* `Stryker.NET (domain)` y `Stryker.NET (application)`
- ✅ **Require branches to be up to date before merging**
- ❌ Deshabilitar force-push y push directo a `main`.

---

## 6. Comandos Locales Útiles

```bash
# Restaurar herramientas locales (ReportGenerator y Stryker.NET)
dotnet tool restore

# Corregir formato antes de hacer commit (evita fallo en CI)
dotnet format whitespace AttendanceSystem.sln

# Verificar formato exactamente como en CI
dotnet format whitespace AttendanceSystem.sln --verify-no-changes --no-restore

# Generar reporte de cobertura local combinado
dotnet test AttendanceSystem.sln -c Release --settings tests/coverlet.runsettings --collect:"XPlat Code Coverage" --results-directory ./TestResults
dotnet reportgenerator -reports:"./TestResults/**/coverage.cobertura.xml" -targetdir:"./coverage-report" -reporttypes:"Html;TextSummary"
```
