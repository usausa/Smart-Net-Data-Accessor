namespace Smart.Data.Accessor.Generator.Sql;

// SQL トークン列の余分な空白を除き、後続処理で扱う SQL の形を整える。
// Normalizes excess whitespace in a SQL token sequence for subsequent processing.
public static class SqlTokenNormalizer
{
    public static IReadOnlyList<Token> Normalize(IReadOnlyList<Token> source)
    {
        // SQL の前後と括弧周辺の余分な空白を除き、ディレクティブ間の空白も正規化する。
        // Remove excess whitespace at SQL boundaries and around parentheses, including between directives.
        var start = 0;
        while ((start < source.Count) && (source[start].TokenType == TokenType.Blank))
        {
            start++;
        }

        var end = source.Count - 1;
        while ((end >= 0) && (source[end].TokenType == TokenType.Blank))
        {
            end--;
        }

        var list = new List<Token>();
        for (var i = start; i <= end; i++)
        {
            var token = source[i];

            var skip = false;
            if (token.TokenType == TokenType.Blank)
            {
                var findLast = TryFindLastTokenTypeWithoutComment(list, out var lastToken);
                if (findLast && (lastToken == TokenType.OpenParenthesis))
                {
                    skip = true;
                }
                else if (findLast && (lastToken == TokenType.Blank))
                {
                    skip = true;
                }
                else if ((i < end) && (source[i + 1].TokenType == TokenType.CloseParenthesis))
                {
                    skip = true;
                }
            }

            if (!skip)
            {
                list.Add(token);
            }
        }

        return list;

        static bool TryFindLastTokenTypeWithoutComment(IReadOnlyList<Token> source, out TokenType tokenType)
        {
            for (var i = source.Count - 1; i >= 0; i--)
            {
                tokenType = source[i].TokenType;
                if (tokenType != TokenType.Comment)
                {
                    return true;
                }
            }

            tokenType = default;
            return false;
        }
    }
}
