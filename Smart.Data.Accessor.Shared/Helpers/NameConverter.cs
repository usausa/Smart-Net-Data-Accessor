namespace Smart.Data.Accessor.Shared.Helpers;

using System.Text;

// 指定された命名規約に従い、既定のテーブル名や列名をカルチャ非依存で変換する。
// Converts default table and column names according to naming conventions, independently of culture.
internal static class NameConverter
{
    private enum CharCategory
    {
        Boundary,
        Upper,
        LowerOrOther
    }

    public static string Convert(string name, NamingConvention convention) => convention switch
    {
        NamingConvention.SnakeCaseLower => ConvertSnakeCase(name, toUpper: false),
        NamingConvention.SnakeCaseUpper => ConvertSnakeCase(name, toUpper: true),
        NamingConvention.LowerCase => ConvertCase(name, toUpper: false),
        NamingConvention.UpperCase => ConvertCase(name, toUpper: true),
        _ => name
    };

    private static string ConvertCase(string name, bool toUpper)
    {
        if (String.IsNullOrEmpty(name))
        {
            return name;
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            builder.Append(toUpper ? Char.ToUpperInvariant(c) : Char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }

    private static string ConvertSnakeCase(string name, bool toUpper)
    {
        if (String.IsNullOrEmpty(name))
        {
            return name;
        }

        // 既存の区切りを保ち、大文字の連続と小文字の境界を語単位に分ける。
        // Preserve existing separators and split words at case and acronym boundaries.
        var builder = new StringBuilder(name.Length + 4);
        var previous = CharCategory.Boundary;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c == '_')
            {
                builder.Append('_');
                previous = CharCategory.Boundary;
                continue;
            }

            if (Char.IsUpper(c))
            {
                if ((previous == CharCategory.LowerOrOther) ||
                    ((previous == CharCategory.Upper) && (i + 1 < name.Length) && Char.IsLower(name[i + 1])))
                {
                    builder.Append('_');
                }
                builder.Append(toUpper ? c : Char.ToLowerInvariant(c));
                previous = CharCategory.Upper;
            }
            else
            {
                builder.Append(toUpper ? Char.ToUpperInvariant(c) : c);
                previous = CharCategory.LowerOrOther;
            }
        }

        return builder.ToString();
    }
}
