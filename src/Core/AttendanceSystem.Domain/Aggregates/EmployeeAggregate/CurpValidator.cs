namespace AttendanceSystem.Domain.Aggregates.EmployeeAggregate;

using System.Text.RegularExpressions;

/// <summary>
/// Normalización y validación de la Clave Única de Registro de Población (CURP) según estructura oficial RENAPO
/// (18 caracteres, fecha real de calendario YYMMDD, sexo H/M/X y clave de entidad federativa válida o NE).
/// </summary>
public static partial class CurpValidator
{
    public const int Length = 18;

    // 4 letras + YYMMDD + sexo (H/M/X) + 32 entidades o NE + 3 consonantes internas + homoclave + dígito
    [GeneratedRegex(
        @"^[A-Z][AEIOUX][A-Z]{2}\d{2}(0[1-9]|1[0-2])(0[1-9]|[12]\d|3[01])[HMX](AS|B[CS]|C[CLMSH]|D[FG]|G[TR]|HG|JC|M[CNS]|N[ETL]|OC|PL|Q[TR]|S[PLR]|T[CSL]|VZ|YN|ZS|NE)[B-DF-HJ-NP-TV-Z]{3}[A-Z0-9]\d$",
        RegexOptions.CultureInvariant)]
    private static partial Regex CurpRegex();

    /// <summary>Normaliza la CURP (recorta espacios y convierte a mayúsculas); devuelve null si está vacía.</summary>
    public static string? Normalize(string? curp)
    {
        if (string.IsNullOrWhiteSpace(curp))
            return null;

        return curp.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Valida la CURP y devuelve un mensaje de error en español si es inválida, o null si es válida.
    /// </summary>
    public static string? Validate(string? curp, bool required)
    {
        var normalized = Normalize(curp);
        if (normalized is null)
            return required ? "La CURP es requerida." : null;

        if (normalized.Length != Length)
            return $"La CURP debe tener exactamente {Length} caracteres.";

        if (!CurpRegex().IsMatch(normalized))
            return "El formato de la CURP no es válido. Verifique letras, fecha de nacimiento, sexo, entidad federativa y homoclave.";

        if (!HasValidCalendarDate(normalized))
            return "La fecha de nacimiento incluida en la CURP no es una fecha válida en el calendario.";

        return null;
    }

    /// <summary>
    /// Normaliza y valida la CURP; lanza <see cref="DomainException"/> si no cumple las reglas.
    /// </summary>
    public static string? NormalizeAndValidate(string? curp, bool required)
    {
        var error = Validate(curp, required);
        if (error is not null)
            throw new DomainException(error);

        return Normalize(curp);
    }

    private static bool HasValidCalendarDate(string normalizedCurp)
    {
        var yy = int.Parse(normalizedCurp.AsSpan(4, 2));
        var month = int.Parse(normalizedCurp.AsSpan(6, 2));
        var day = int.Parse(normalizedCurp.AsSpan(8, 2));

        // Posición 17 (índice 16): dígito '0'-'9' corresponde a 1900-1999; letra 'A'-'Z' a 2000-2099.
        var year = char.IsAsciiDigit(normalizedCurp[16]) ? 1900 + yy : 2000 + yy;

        if (month < 1 || month > 12)
            return false;

        return day >= 1 && day <= DateTime.DaysInMonth(year, month);
    }
}
