using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using static Wangk.Base.SearchFilter;

namespace Wangk.Base
{
    /// <summary>
    /// SqlServer SQL 帮助类
    /// </summary>
    public class SqlServerSQLHelper
    {
        #region 只读 SQL 安全性验证
        /// <summary>
        /// SqlServer 只读 SQL 安全性验证
        /// </summary>
        /// <remarks>
        /// 按关键字判断是否包含不安全操作
        /// </remarks>
        /// <param name="sql">待校验的 SQL 语句</param>
        public static void ValidateReadOnlySql(string sql)
        {
            if (sql.Length > 64 * 1024)
            {
                throw new Exception("SQL语句过长");
            }

            var dangerousPatterns = new[]
            {
                @"\b(INSERT|UPDATE|DELETE|MERGE|UPSERT|DROP|CREATE|ALTER|TRUNCATE|RENAME)\b",
                @"\b(EXEC|EXECUTE|xp_cmdshell|SP_EXECUTESQL|CALL)\b",
                @"\b(GRANT|REVOKE|DENY)\b",
                @"\b(BACKUP|RESTORE|SHUTDOWN|KILL|DBCC|CHECKPOINT|RECONFIGURE)\b",
                @"\b(OPENROWSET|OPENQUERY|OPENDATASOURCE|BULK|WRITETEXT|UPDATETEXT|READTEXT)\b",
                @"\b(INTO|WAITFOR|COMMIT|ROLLBACK|SAVEPOINT|BEGIN|DECLARE)\b",
                @"\b(NEXTVAL)\b",
                @"\bNEXT\s+VALUE\s+FOR\b"
            };

            var upperSql = sql.ToUpper();

            foreach (var pattern in dangerousPatterns)
            {
                if (Regex.IsMatch(upperSql, pattern, RegexOptions.IgnoreCase))
                {
                    throw new Exception("SQL语句包含不安全操作");
                }
            }
        }
        #endregion

        #region 创建 SqlServer where 子句和参数, 不含 where
        /// <summary>
        /// 创建 SqlServer where 子句和参数, 不含 where
        /// </summary>
        /// <param name="filter">搜索过滤器</param>
        public static (string WhereClause, Dictionary<string, object> Parameters) BuildWhereClauseAndParameters(SearchFilter filter)
        {
            var parameters = new Dictionary<string, object>();

            if (!string.IsNullOrWhiteSpace(filter?.Id))
            {
                parameters.Add("@Id", filter.Id);
            }

            if (filter?.Parameters != null)
            {
                foreach (var kvp in filter.Parameters)
                {
                    var paramName = kvp.Key.StartsWith("@") ? kvp.Key : "@" + kvp.Key;
                    parameters[paramName] = kvp.Value;
                }
            }

            if (filter?.Filters is null || !filter.Filters.Any())
            {
                return (string.Empty, parameters);
            }

            var paramList = new List<string>();
            var paramIndex = 0;

            foreach (var filteItem in filter.Filters)
            {
                if (filteItem.Items is null || !filteItem.Items.Any())
                {
                    continue;
                }

                var filteExpression = string.Empty;

                foreach (var item in filteItem.Items)
                {
                    var FieldFilterItemExpression = BuildFieldFilterItemExpression(filteItem.FieldName, filteItem.DataType, item, ref paramIndex, parameters);

                    if (string.IsNullOrWhiteSpace(filteExpression))
                    {
                        filteExpression = FieldFilterItemExpression;
                    }
                    else
                    {
                        string logicalOp = item.Condition == SearchFilter.SearchFilterCondition.Or ? " or " : " and ";
                        filteExpression = $"{filteExpression} {logicalOp} {FieldFilterItemExpression}";
                    }

                }

                if (!string.IsNullOrWhiteSpace(filteExpression))
                {
                    paramList.Add($"({filteExpression})");
                }
            }

            return (paramList.Any() ? " and " + string.Join(" and ", paramList) : string.Empty, parameters);
        }

        /// <summary>
        /// 将字段名转换为首字母大写（支持点号分隔的多段）
        /// </summary>
        private static string ToPascalCase(string fieldName)
        {
            if (string.IsNullOrWhiteSpace(fieldName))
                return fieldName;

            var parts = fieldName.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                if (!string.IsNullOrEmpty(parts[i]))
                {
                    char first = char.ToUpper(parts[i][0]);
                    string rest = parts[i].Length > 1 ? parts[i].Substring(1) : "";
                    parts[i] = first + rest;
                }
            }
            return string.Join(".", parts);
        }

        /// <summary>
        /// 转义 SqlServer 关键字
        /// </summary>
        private static string EscapeSqlServerIdentifier(string fieldName)
        {
            if (fieldName.Contains('[') || fieldName.Contains(']'))
                return fieldName;

            var parts = fieldName.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrWhiteSpace(part))
                    continue;

                parts[i] = "[" + part + "]";
            }
            return string.Join(".", parts);
        }

        private static string BuildFieldFilterItemExpression(string fieldName, string dataType, SearchFilter.FieldFilterItem item, ref int paramIndex, Dictionary<string, object> parameters)
        {
            fieldName = ToPascalCase(fieldName);
            fieldName = EscapeSqlServerIdentifier(fieldName);

            if (item.CompareOperator == SearchFilterCompareOperator.IsNull)
            {
                return $"{fieldName} is null";
            }
            if (item.CompareOperator == SearchFilterCompareOperator.IsNotNull)
            {
                return $"{fieldName} is not null";
            }

            string paramName = $"wp{paramIndex++}";
            parameters.Add(paramName, SearchFilter.ConvertValue(dataType, item.Value));

            switch (item.CompareOperator)
            {
                case SearchFilter.SearchFilterCompareOperator.Equals:
                    return $"{fieldName} = @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.Contains:
                    return $"{fieldName} LIKE '%' + @{paramName} + '%' ESCAPE '\\'";
                case SearchFilter.SearchFilterCompareOperator.StartsWith:
                    return $"{fieldName} LIKE @{paramName} + '%' ESCAPE '\\'";
                case SearchFilter.SearchFilterCompareOperator.EndsWith:
                    return $"{fieldName} LIKE '%' + @{paramName} ESCAPE '\\'";
                case SearchFilter.SearchFilterCompareOperator.GreaterThan:
                    return $"{fieldName} > @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.LessThan:
                    return $"{fieldName} < @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.GreaterThanOrEquals:
                    return $"{fieldName} >= @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.LessThanOrEquals:
                    return $"{fieldName} <= @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.NotEquals:
                    return $"{fieldName} <> @{paramName}";
                case SearchFilter.SearchFilterCompareOperator.NotContains:
                    return $"{fieldName} NOT LIKE '%' + @{paramName} + '%' ESCAPE '\\'";
                default:
                    throw new NotSupportedException($"不支持的比较运算符: {item.CompareOperator}");
            }
        }

        #endregion
    }
}
