using Newtonsoft.Json;
using System.ComponentModel;
using System.Data;
using System.Dynamic;

namespace MetaPonder.SharpKit.Extensions;

/// <summary>
/// DataTable/DataSet conversion helpers.
/// Replaces: ExtensionMethods.ToDynamic, MiscFunc.ConvertToDatatable,
///           MiscFunc.ToDataTable, MiscFunc.DataTableToClassList, etc.
/// </summary>
public static class DataTableExtensions
{
    /// <summary>
    /// DataTable → List&lt;dynamic&gt; (ExpandoObject).
    /// Same as your existing ToDynamic — works with JSON serialization.
    /// </summary>
    public static List<dynamic> ToDynamic(this DataTable dt)
    {
        var list = new List<dynamic>();
        foreach (DataRow row in dt.Rows)
        {
            dynamic obj = new ExpandoObject();
            var dict = (IDictionary<string, object>)obj;
            foreach (DataColumn col in dt.Columns)
                dict[col.ColumnName] = row[col] == DBNull.Value ? null! : row[col];
            list.Add(obj);
        }
        return list;
    }

    /// <summary>
    /// DataTable → List&lt;T&gt; using reflection (like DataTableToClassList).
    /// </summary>
    public static List<T> ToList<T>(this DataTable dt) where T : new()
    {
        var columns = dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName.ToLower()).ToList();
        var properties = typeof(T).GetProperties();

        return dt.AsEnumerable().Select(row =>
        {
            var obj = new T();
            foreach (var prop in properties)
            {
                if (columns.Contains(prop.Name.ToLower()))
                {
                    var val = row[prop.Name];
                    if (val != DBNull.Value)
                        prop.SetValue(obj, val);
                }
            }
            return obj;
        }).ToList();
    }

    /// <summary>
    /// List&lt;T&gt; → DataTable (like ToDataTable/ListToDataTable).
    /// </summary>
    public static DataTable ToDataTable<T>(this IList<T> data)
    {
        var props = TypeDescriptor.GetProperties(typeof(T));
        var table = new DataTable();

        for (int i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            var propType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            table.Columns.Add(prop.Name, propType);
        }

        foreach (T item in data)
        {
            var values = new object[props.Count];
            for (int i = 0; i < values.Length; i++)
                values[i] = props[i].GetValue(item) ?? DBNull.Value;
            table.Rows.Add(values);
        }
        return table;
    }

    /// <summary>
    /// IDataReader → DataSet (multiple result sets).
    /// Replaces: MiscFunc.ConvertDataReaderToDataSet
    /// </summary>
    public static DataSet ToDataSet(this IDataReader reader)
    {
        var ds = new DataSet();
        int i = 0;
        while (!reader.IsClosed)
        {
            var dt = new DataTable("Table" + (i+1));
            dt.Load(reader);
            ds.Tables.Add(dt);
            i++;
        }
        return ds;
    }

    /// <summary>
    /// DataTable → XML string (with ActionData root).
    /// Replaces: MiscFunc.DataTableToXMLString
    /// </summary>
    public static string ToXmlString(this DataTable dt, string tableName = "ActionData")
    {
        dt.TableName = tableName;
        using var sw = new StringWriter();
        dt.WriteXml(sw);
        return sw.ToString();
    }

    /// <summary>
    /// Dynamic/JSON → DataTable.
    /// Replaces: CommonFunctions.ConvertToDatatable
    /// </summary>
    public static DataTable JsonToDataTable(dynamic data)
    {
        var list = Enumerable.ToList<dynamic>(data);
        var json = JsonConvert.SerializeObject(list);
        return JsonConvert.DeserializeObject<DataTable>(json)!;
    }

    /// <summary>
    /// Generates a new GUID and returns it as a 32-character hexadecimal string without hyphens.
    /// </summary>
    /// <returns>A 32-character unique identifier.</returns>
    public static string GuidSingle()
    {
        return Guid.NewGuid().ToString().Replace("-", "");
    }

    /// <summary>
    /// Generates two independent GUIDs and concatenates them into a 64-character hexadecimal string without hyphens.
    /// </summary>
    /// <returns>A 64-character unique identifier with an extremely low probability of collision.</returns>
    public static string GuidDouble()
    {
        return Guid.NewGuid().ToString().Replace("-", "") + Guid.NewGuid().ToString().Replace("-", "");
    }


}
