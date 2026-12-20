namespace Smart.Data.Accessor.Generator.Sql.Nodes;

using System.Text;

// SQL トークン列を、実行時 SQL と C# コードを生成するためのノード列に変換する。
// ディレクティブの検証に必要な情報も収集する。
// Converts SQL tokens into nodes for generating runtime SQL and C# code,
// collecting information needed to validate directives.
internal sealed class NodeBuilder
{
    private readonly IReadOnlyList<Token> tokens;

    private readonly List<NodeBase> pragmaNodes = [];

    private readonly List<NodeBase> bodyNodes = [];

    private readonly List<string> unknownPragmas = [];

    private readonly StringBuilder sql = new();

    private int current;

    public NodeBuilder(IReadOnlyList<Token> tokens)
    {
        this.tokens = tokens;
    }

    public IReadOnlyList<string> UnknownPragmas => unknownPragmas;

    public enum BraceBalance
    {
        Balanced,
        UnclosedBlock,   // SDA0505: An opening brace is not closed.
        ExtraClose // SDA0506: A closing brace has no matching opening brace.
    }

    public static BraceBalance CheckBraceBalance(IReadOnlyList<NodeBase> nodes)
    {
        // 埋め込みコードが生成後の C# 構文を壊さないよう、リテラルや行コメントを除いて括弧の対応を調べる。
        // Check brace balance outside literals and line comments so embedded code does not break generated C# syntax.
        var depth = 0;
        foreach (var node in nodes)
        {
            if (node is not CodeNode code)
            {
                continue;
            }

            var codeText = code.Code;
            for (var i = 0; i < codeText.Length; i++)
            {
                switch (codeText[i])
                {
                    case '"':
                        i = SkipLiteral(codeText, i, '"');
                        break;
                    case '\'':
                        i = SkipLiteral(codeText, i, '\'');
                        break;
                    case '/' when (i + 1 < codeText.Length) && (codeText[i + 1] == '/'):
                        i = codeText.Length;
                        break;
                    case '{':
                        depth++;
                        break;
                    case '}':
                        depth--;
                        if (depth < 0)
                        {
                            return BraceBalance.ExtraClose;
                        }
                        break;
                }
            }
        }

        return depth > 0 ? BraceBalance.UnclosedBlock : BraceBalance.Balanced;
    }

    private static int SkipLiteral(string text, int i, char delimiter)
    {
        for (var j = i + 1; j < text.Length; j++)
        {
            if (text[j] == '\\')
            {
                j++;
                continue;
            }
            if (text[j] == delimiter)
            {
                return j;
            }
        }
        return text.Length;
    }

    private Token? NextToken() => current + 1 < tokens.Count ? tokens[++current] : null;

    private void Flush()
    {
        if (sql.Length > 0)
        {
            bodyNodes.Add(new SqlNode(sql.ToString()));
            sql.Clear();
        }
    }

    private void AddPragmaNode(NodeBase node)
    {
        Flush();
        pragmaNodes.Add(node);
    }

    private void AddBody(NodeBase node)
    {
        Flush();
        bodyNodes.Add(node);
    }

    public IReadOnlyList<NodeBase> Build()
    {
        // SQL 断片と埋め込みディレクティブを分離し、ファイル先頭に出力するプラグマを先にまとめる。
        // Separate SQL fragments from embedded directives and place file-level pragmas first.
        while (current < tokens.Count)
        {
            var token = tokens[current];
            switch (token.TokenType)
            {
                case TokenType.Block:
                    sql.Append(token.Value.Trim());
                    break;
                case TokenType.OpenParenthesis:
                    sql.Append(token.Value.Trim());
                    break;
                case TokenType.Comma:
                    sql.Append(token.Value.Trim());
                    break;
                case TokenType.Blank:
                    sql.Append(' ');
                    break;
                case TokenType.CloseParenthesis:
                    sql.Append(token.Value.Trim());
                    break;
                case TokenType.Hint:
                    sql.Append("/*+ ").Append(token.Value).Append(" */");
                    break;
                case TokenType.Comment:
                    ParseComment(token.Value.Trim());
                    break;
            }

            current++;
        }

        Flush();
        TrimBodyEdges();

        return pragmaNodes.Concat(bodyNodes).ToList();
    }

    private void TrimBodyEdges()
    {
        // プラグマの移動によって実行 SQL の端に余分な空白が残るのを防ぐ。
        // Avoid leaving extra whitespace at the SQL boundaries after pragmas are moved.
        if ((bodyNodes.Count > 0) && (bodyNodes[0] is SqlNode first))
        {
            var trimmed = first.Sql.TrimStart();
            if (trimmed.Length == 0)
            {
                bodyNodes.RemoveAt(0);
            }
            else if (trimmed.Length != first.Sql.Length)
            {
                bodyNodes[0] = new SqlNode(trimmed);
            }
        }

        if ((bodyNodes.Count > 0) && (bodyNodes[^1] is SqlNode last))
        {
            var trimmed = last.Sql.TrimEnd();
            if (trimmed.Length == 0)
            {
                bodyNodes.RemoveAt(bodyNodes.Count - 1);
            }
            else if (trimmed.Length != last.Sql.Length)
            {
                bodyNodes[^1] = new SqlNode(trimmed);
            }
        }
    }

    private void ParseComment(string value)
    {
        // Pragma
        // プラグマ
        if (value.StartsWith("!helper", StringComparison.Ordinal))
        {
            AddPragmaNode(new UsingNode(true, value[7..].Trim()));
            return;
        }

        if (value.StartsWith("!using", StringComparison.Ordinal))
        {
            AddPragmaNode(new UsingNode(false, value[6..].Trim()));
            return;
        }

        // SDA0504: Unknown pragma.
        if (value.StartsWith("!", StringComparison.Ordinal))
        {
            var pragmaToken = value[1..];
            var spaceIndex = pragmaToken.IndexOf(' ');
            unknownPragmas.Add(spaceIndex >= 0 ? pragmaToken[..spaceIndex] : pragmaToken);
            return;
        }

        // Code
        // コード
        if (value.StartsWith("%", StringComparison.Ordinal))
        {
            AddBody(new CodeNode(value[1..].Trim()));
        }

        // Raw
        // SQL の直接埋め込み
        if (value.StartsWith("#", StringComparison.Ordinal))
        {
            SkipToken();
            AddBody(new RawSqlNode(value[1..].Trim()));
        }

        // Parameter
        // パラメータ
        if (value.StartsWith("@", StringComparison.Ordinal))
        {
            var hasParenthesis = SkipToken();
            AddBody(new ParameterNode(value[1..].Trim(), hasParenthesis));
        }
    }

    private bool SkipToken()
    {
        var hasParenthesis = false;
        var token = NextToken();

        while ((token is not null) && (token.TokenType == TokenType.Blank))
        {
            token = NextToken();
        }

        if (token is not null)
        {
            if (token.TokenType == TokenType.OpenParenthesis)
            {
                hasParenthesis = true;

                var count = 1;
                while ((count > 0) && ((token = NextToken()) is not null))
                {
                    if (token.TokenType == TokenType.OpenParenthesis)
                    {
                        count++;
                    }
                    else if (token.TokenType == TokenType.CloseParenthesis)
                    {
                        count--;
                    }
                }
            }
        }

        return hasParenthesis;
    }
}
