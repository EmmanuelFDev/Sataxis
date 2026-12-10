using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Campos efectivamente usados por roles. Admite campos nuevos; no presume permiso de ejecución.</summary>
public static class SapRfcCompatibilityContract
{
    public static IReadOnlyList<string> Functions { get; } = Array.AsReadOnly(new[] {
        "BAPI_USER_GET_DETAIL", "BAPI_USER_ACTGROUPS_ASSIGN", "BAPI_TRANSACTION_COMMIT",
        "PRGN_RFC_CHANGE_USERS_IN_AGRS", "RFC_READ_TABLE" });
    public static IReadOnlyList<string> Tables { get; } = Array.AsReadOnly(new[] {
        "USR02", "AGR_DEFINE", "AGR_FLAGS", "AGR_AGRS", "AGR_USERS" });

    public static SapRfcFieldDescription[] RequiredFields(string function)
    {
        var fields = new List<SapRfcFieldDescription>();
        void Add(string path, string type, int length = 0, string direction = "") =>
            fields.Add(new SapRfcFieldDescription { Path = path, DataType = type, Length = length, Direction = direction });
        void Returns(string direction)
        {
            Add("RETURN", direction == "EXPORT" ? "STRUCTURE" : "TABLE", direction: direction);
            Add("RETURN.TYPE", "CHAR", 1); Add("RETURN.ID", "CHAR", 20); Add("RETURN.NUMBER", "NUM", 3);
        }
        switch (function)
        {
            case "BAPI_USER_GET_DETAIL":
            case "BAPI_USER_ACTGROUPS_ASSIGN":
                Add("USERNAME", "CHAR", 12, "IMPORT");
                Add("ACTIVITYGROUPS", "TABLE", direction: "TABLES");
                Add("ACTIVITYGROUPS.AGR_NAME", "CHAR", 30);
                Add("ACTIVITYGROUPS.FROM_DAT", "DATE", 8); Add("ACTIVITYGROUPS.TO_DAT", "DATE", 8);
                Add("ACTIVITYGROUPS.ORG_FLAG", "CHAR", 1);
                Returns("TABLES");
                break;
            case "BAPI_TRANSACTION_COMMIT":
                Add("WAIT", "CHAR", 1, "IMPORT"); Returns("EXPORT");
                break;
            case "PRGN_RFC_CHANGE_USERS_IN_AGRS":
                Add("ADD_USERS_TO_ACTGROUPS", "TABLE", direction: "TABLES");
                Add("ADD_USERS_TO_ACTGROUPS.AGR_NAME", "CHAR", 30); Add("ADD_USERS_TO_ACTGROUPS.UNAME", "CHAR", 12);
                Add("ADD_USERS_TO_ACTGROUPS.FROM_DAT", "DATE", 8); Add("ADD_USERS_TO_ACTGROUPS.TO_DAT", "DATE", 8);
                Add("ADD_USERS_TO_ACTGROUPS.ORG_FLAG", "CHAR", 1);
                foreach (var suffix in new[] { "NOT_AUTHORIZED", "ENQUEUED", "NOT_EXISTING" })
                { Add("NUMBER_" + suffix, "INT4", 4, "EXPORT"); Add(suffix, "TABLE", direction: "TABLES"); }
                break;
            case "RFC_READ_TABLE":
                Add("QUERY_TABLE", "CHAR", 30, "IMPORT"); Add("ROWCOUNT", "INT4", 4, "IMPORT");
                Add("OPTIONS", "TABLE", direction: "TABLES"); Add("OPTIONS.TEXT", "CHAR", 72);
                Add("FIELDS", "TABLE", direction: "TABLES"); Add("FIELDS.FIELDNAME", "CHAR", 30);
                Add("FIELDS.OFFSET", "NUM", 6); Add("FIELDS.LENGTH", "NUM", 6);
                Add("DATA", "TABLE", direction: "TABLES"); Add("DATA.WA", "CHAR", 512);
                break;
            default: throw new ArgumentException("Función fuera del diagnóstico de compatibilidad SAP.");
        }
        return fields.ToArray();
    }

    public static string Validate(string function, IReadOnlyCollection<SapRfcFieldDescription> actual)
    {
        if (actual == null || actual.Count > 2000 || actual.Any(x => x == null || string.IsNullOrEmpty(x.Path))
            || actual.Select(x => x.Path).Distinct(StringComparer.Ordinal).Count() != actual.Count)
            return "La descripción RFC está incompleta o tiene campos duplicados.";
        foreach (var required in RequiredFields(function))
        {
            var found = actual.SingleOrDefault(x => x.Path == required.Path);
            if (found == null) return "Falta el campo RFC requerido: " + required.Path + ".";
            if (found.DataType != required.DataType || found.Direction != required.Direction
                || required.Length != 0 && found.Length != required.Length)
                return "No coincide el tipo, dirección o longitud del campo RFC: " + required.Path + ".";
        }
        return "";
    }
}
