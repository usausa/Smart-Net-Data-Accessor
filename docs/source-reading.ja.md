# Source Generator ソースリーディングガイド

Smart.Data.AccessorのSource Generatorは、アクセサの宣言とSQLから、そのメソッド専用のADO.NETコードを生成する。型や属性、SQLの構造は生成時に調べ、引数の値やDBの結果は生成されたコードが実行時に扱う。

本書は `Smart.Data.Accessor.Generator` の現行実装を、情報が変換される順に読むためのガイドである。各段階で「何が入力か」「何が決まるか」「生成コードのどこに現れるか」を対応付ける。属性の網羅的な使い方は [README](../README.md)、診断一覧は [Diagnostics.md](../Diagnostics.md)、プロバイダ別Builderの拡張は [Generator作成ガイド](generator-guide.ja.md) を参照する。

本書は、全体の流れをつかむ概念編、実装を追う詳細編、メソッドの索引で構成する。最初からすべて読む必要はない。まず次の順で通し例を追い、必要な詳細に進む。

| 順番 | 読む場所 | 確認すること |
| --- | --- | --- |
| 1 | [通し例の宣言とSQL](#step-1) | 入力と実行時のSQLがどう対応するか |
| 2 | [生成への入口](#step-2) → [宣言の解析](#step-3) | 入力をどう集め、何をModelに記録するか |
| 3 | [SQLの解析](#step-5) → [コード片の生成](#step-6) | SQLのコメントが条件分岐やパラメータにどう変わるか |
| 4 | [メソッド本体](#step-7) → [行の変換](#step-8) | コード片と型情報がどのように実装へ組み込まれるか |
| 5 | [生成物とテスト](#step-13) | 実際の生成コードと実行結果で理解を確かめる |

たとえば条件付きSQLを調べるときは、`DynamicAccessor.QueryByOptionalId`の宣言とSQLを開き、`BuildAccessorModel` → `CompleteModel` → `NodeBuilder` → `NodeEmitter` → `AccessorSourceBuilder`の順に追う。インラインSQLは`BuildAccessorModel`から直接SQL解析に入り、ファイルSQLは`CompleteModel`で結び付けられる。

<a id="contents"></a>

## 全体目次

| 範囲 | 主に横に開くソース | 読み取ること |
| --- | --- | --- |
| [概念編: 処理フローと生成コード](#concepts) | 主経路全体とDynamicAccessorの生成物 | 入力・中間情報・生成コードの対応 |
| [1. 入口・増分パイプライン・登録コード](#pipeline) | DataAccessorGenerator、RegistrationModelBuilder | Initializeのデータ依存、コールバック、診断とAddSource、DI登録 |
| [2. C#宣言から生成計画を作る](#model) | AccessorModelBuilder、ValueBindingResolver | 長いBuildAccessorModelを段階に分け、属性・引数・戻り値・列情報を追う |
| [3. SQLの解決・解析・SQL構築コード](#sql) | CompleteModel、SqlTokenizer、NodeBuilder、NodeEmitter | SQLファイルの選択、カーソルとノード、静的／動的SQL、参照の補完検証 |
| [4. アクセサ実装と行マッピングの出力](#emission) | AccessorSourceBuilder | EmitMethodの組み立て、接続の寿命、実行API、OUT値、列名照合とハッシュ最適化 |
| [5. 標準QueryBuilderと共有部品](#builders) | Builders配下、Shared/Builders配下 | 別Generatorとの結合契約、操作別Model、SQLヘルパーの生成 |
| [6. データ構造・補助メソッド・診断](#reference) | Models配下、Helpers配下、Diagnostics | 各情報を作る場所と使う場所、等価性、名前と型の解決、テストとの対応 |
| [7. 通し例をローカル変数から実行結果まで追う](#walkthrough) | 主経路の各メソッドとDynamicAccessorの生成物 | 一つの入力の状態遷移、二つの実行時入力、条件を一つ変えたときの生成差分 |
| [付録: メソッドと直接呼び出しの索引](#method-index) | Generator本体とリンクされるSharedソース全体 | 229件の明示宣言の定義位置、直接の呼び出し元・先、対応する解説章 |

最初は概念編の通し例を読み、詳細編1 → 2 → 3 → 4で生成の主経路を追う。続いて5で標準Builder、6でデータと補助処理を補い、7で各段階を一つの具体例につなぐ。末尾の索引はソースリーディング中の逆引きに使い、各行の「解説」から該当節へ直接戻れる。索引はGenerator内166件とShared内63件の明示的なメソッド・コンストラクタ・変換演算子・ローカル関数を対象とする。

呼び出し関係には、Generatorが直接呼ぶ処理、Roslynへ登録して後で呼ばれる処理、文字列として生成コードに書き込む実行時の処理、の三種類がある。詳細編ではこれらを区別する。たとえばEmitMethodを読むときは、Generator内のEmitInvocationへの呼び出しと、生成されるExecuteReaderへの呼び出しを別々に追う。

通し例には既存テストの `DynamicAccessor.QueryByOptionalId` を使う。生成コードの抜粋は実際の出力を基に、名前空間の完全修飾やインデントなどを読みやすく整理したものとする。`text` のコードブロックは、情報の流れを表す模式図であり、実在するオブジェクトの完全なダンプではない。

## ソースと並べるときの読み方

各メソッドは、**呼び出し元 → 入力と戻り値の契約 → ローカル変数と分岐 → 次段に残す情報 → 生成コード**の順に読む。`return null`、空の配列、空のコード文字列、診断を伴うModelは、それぞれ別の意味を持つ。[Modelの契約](#reference-contracts)を開き、呼び出し側が何を採用するかまで確認する。

名前を読むときも、何を識別しているかを分ける。

| 名前 | 識別するもの | 通し例 |
| --- | --- | --- |
| SQLキー | AdditionalFilesからSQL本文を引く単位 | `DynamicAccessor.QueryByOptionalId` |
| C#引数名 | 生成メソッド内で値を参照する名前 | `id` |
| DBパラメータ名 | CommandTextのmarkerとDbParameterを対応させる名前 | `@p0` |
| マッピングのキー | 共有できる行変換の単位 | 要素型＋record構築方式＋ColumnInfo列 |
| hint名 | Roslynへ追加する生成ファイルの識別名 | `Smart_Data_Accessor_Tests_Accessors_DynamicAccessor.g.cs` |

出力も一種類ではない。アクセサのメソッド本体と行マッパー、標準BuilderのSQL準備ヘルパー、レジストリ初期化子、明示的なDI登録メソッドは、入力と出力単位が異なる。ファイルが違っていても同じpartial classで結合するものと、実行時に登録先のAPIで結合するものがある。[詳細編1](#pipeline)と[詳細編5](#builders)でその境界を追う。

本書のソース位置は、Smart-Net-Data-Accessorの3.4.0（コミット`12a06d5`）に値の束縛の共通化（`ValueBindingResolver`）と、Builderの値引数と列の組（`ParameterPairing`）を加えたソースを基準とする。後の変更で行番号がずれた場合は、併記したメソッド名で探す。

## 概念編の目次

1. [全体像と通し例](#step-1)
2. [生成への入口をつくる](#step-2)
3. [C#の宣言を生成計画へ変える](#step-3)
4. [メソッドとSQL本文を結び付ける](#step-4)
5. [SQLを固定文字列・値・C#コードに分ける](#step-5)
6. [ノードをSQL構築コードへ変える](#step-6)
7. [生成計画からメソッド全体を組み立てる](#step-7)
8. [結果の行をオブジェクトへ変える](#step-8)
9. [生成コードをコンパイルへ戻す](#step-9)
10. [変更時に再生成する範囲を絞る](#step-10)
11. [診断を情報の流れとして読む](#step-11)
12. [SQLの構築方法を差し替える経路](#step-12)
13. [実際のソースと生成物を往復する](#step-13)

<a id="concepts"></a>

## 概念編: 処理フローと生成コード

<a id="step-1"></a>

### 1. 全体像と通し例

#### 1.1 生成時と実行時の境界

```mermaid
flowchart TD
    subgraph Build[生成時]
        A[C#のクラス・メソッド・属性] --> B[宣言の解析とModel化]
        S[AdditionalFilesのSQL本文] --> C[SQLの解決と解析]
        B --> C
        C --> D[参照の補完検証]
        D --> E[完成したAccessorModel]
        O[MSBuild由来の生成オプション] --> F[C#ソースの出力]
        E --> F
        F --> G[利用側のC#コンパイル]
    end
    subgraph Runtime[実行時]
        G --> H[生成されたpartialメソッド]
        I[呼び出し引数] --> H
        H --> J[SQL文字列とDbParameter]
        J --> K[DBコマンドの実行]
        K --> L[列番号の解決と行の変換]
        L --> M[宣言された形の戻り値]
    end
```

図のSQL解決はファイル方式の経路である。`[Sql("...")]` のインラインSQLは、C#のソース位置を使って診断できるように、宣言を解析する段階で同じSQL解析処理へ渡される。

| 判断すること | 生成時に分かる情報 | 実行時に残る情報 |
| --- | --- | --- |
| SQLの組み立て | 固定部分、条件のC#式、パラメータの出現位置 | 条件式の評価結果、引数の値、INリストの件数 |
| DBの呼び出し | Execute / Queryなどの種別、同期・非同期、接続の取得方法 | 接続の状態、DBとのI/O |
| 行の変換 | 対象プロパティ、期待する列名、読み取りAPI、変換器 | 実際の列順、欠落列、DB NULL、列の値 |
| インスタンス生成 | コンストラクタに必要な依存型 | 使用するプロバイダや注入サービスのインスタンス |

SQLのテーブルや列をDBに問い合わせる処理はGeneratorにない。特に、戻り値のマッピング情報はC#の型から取得する。SQLのSELECT句を解析して列型を推論するわけではない。

#### 1.2 入力になる宣言とSQL

宣言の出典は [DynamicAccessor.cs](../Smart.Data.Accessor.Tests/Accessors/DynamicAccessor.cs)。ここでは3メソッドのうち1つを抜き出す。

```csharp
[DataAccessor]
internal sealed partial class DynamicAccessor
{
    [Query]
    public partial IReadOnlyList<DataEntity> QueryByOptionalId(
        DbConnection con, int? id);
}
```

[DataEntity.cs](../Smart.Data.Accessor.Tests/Models/DataEntity.cs) の読み取り対象は次の4プロパティである。

| プロパティ | CLR型 | 既定の列名 |
| --- | --- | --- |
| `Id` | `long` | `Id` |
| `Name` | `string` | `Name` |
| `Type` | `int` | `Type` |
| `Kind` | `DataType`（基底型は`int`） | `Kind` |

対応する [DynamicAccessor.QueryByOptionalId.sql](../Smart.Data.Accessor.Tests/Sql/DynamicAccessor.QueryByOptionalId.sql) は次のとおり。

```sql
SELECT Id, Name, Type, Kind FROM Data
/*% if (id != null) { */
WHERE Id >= /*@ id */0
/*% } */
```

SQLツールで実行すれば、コメントを無視した `WHERE Id >= 0` のSQLとして扱える。アクセサ経由では、`id` があるときだけWHERE句を構築し、`0` を捨ててDBパラメータを配置する。

```text
QueryByOptionalId(con, null)
    SQL: SELECT Id, Name, Type, Kind FROM Data
    Parameters: なし

QueryByOptionalId(con, 5)
    SQL: SELECT Id, Name, Type, Kind FROM Data WHERE Id >= @p0
    Parameters: @p0 = 5
```

上の表示では末尾空白を省略している。この差をつくるのは、生成されたメソッド内の通常のC#の`if`である。

<a id="step-2"></a>

### 2. 生成への入口をつくる

読む場所: [DataAccessorGenerator.cs](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs) の `Initialize`、[Smart.Data.Accessor.targets](../Smart.Data.Accessor.targets)、[Smart.Data.Accessor.props](../Smart.Data.Accessor.props)。

`Initialize` は、その場で全ソースを読んでファイルを書くメソッドではない。**入力の変化に対して、どの変換を実行するかをRoslynへ登録する場所**である。まず、以下の独立した入力を見つける。

| 入力 | 取得方法 | 後続へ渡す情報 |
| --- | --- | --- |
| アクセサ宣言 | `ForAttributeWithMetadataName` で `[DataAccessor]` を探す | 対象の構文、型シンボル、意味解析情報 |
| SQLファイル | `AdditionalTextsProvider` | 拡張子を除いたファイル名と本文 |
| 生成設定 | `AnalyzerConfigOptionsProvider` | `OptionModel`（SQLフォルダ名、`SkipLocalsInit`） |
| コンパイル情報 | `CompilationProvider` | unsafe設定、後段の未解決参照の問い合わせ先 |

SQLは任意のディレクトリをGeneratorが直接検索するのではなく、MSBuildが`AdditionalFiles`として渡す。`.targets` は既定で `**\Sql\*.sql` を登録し、Generator側でも拡張子と親ディレクトリ名を確認する。フォルダ名は `SmartDataAccessor_SqlFolder` で変更できる。

`ForAttributeWithMetadataName` の意味は「属性名の文字列が書かれた構文を拾う」より強い。Roslynが属性の型を解決した結果を受け取るので、`using`や別名を使った表記にも対応できる。後続では、構文を継ぎ足して推測する代わりに `INamedTypeSymbol` や `IMethodSymbol` から型と属性の情報を取得する。

この段階から、宣言側とSQL側は別の入力として扱われる。SQL本文だけの変更に、C#の型情報の抽出を結び付ける必要がないためである。

<a id="step-3"></a>

### 3. C#の宣言を生成計画へ変える

読む場所: [AccessorModelBuilder.cs](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs) の `BuildClassResult` → `BuildAccessorModel` → `ClassifyReturn` / `BuildColumnInfos`。対応するデータ構造は [Models](../Smart.Data.Accessor.Generator/Models)。

#### 3.1 Modelは「あとでコードを書くための決定事項」

`BuildClassResult` は、対象クラスが生成可能な形かを検証する。たとえば、通常のトップレベルの非ジェネリックな`partial class`が対象であり、static・abstract・record・file-local・入れ子のアクセサなどは診断の対象になる。戻り値のエンティティとして使うrecordは、アクセサ自身のrecordとは別の話である。

その後、`BuildAccessorModel` が宣言を次の階層へ整理する。

```text
AccessorModel                         1アクセサ分の生成計画
    Namespace / ClassName             出力するpartial classの識別
    RequiresConnectionFactory         プロバイダが必要か
    Injects                           コンストラクタ依存
    Methods[]                         メソッド単位の生成計画
        MethodModel
            MethodType / SqlSource    実行方法とSQLの取得方法
            ReturnShape               戻り値に合わせた制御フロー
            Parameters[]              引数の役割とDBへの渡し方
            QueryColumns[]            行の読み取りと構築方法
            SQL関連フィールド         SQL解析後に確定するコード片
```

ここに型シンボルを持ち越さず、型名、enum値、bool値、record、`EquatableArray<T>`などへ落とす。たとえば「戻り値の型シンボル」から「リストを作り、各行を`DataEntity`として読む」という決定事項に変える。これにより、出力側はRoslynで型を調べ直さずにコードを書ける。

通し例の主要部分は次のようになる。これは説明用にフィールドを絞った表示である。

```text
AccessorModel
    ClassName = DynamicAccessor
    RequiresConnectionFactory = false

MethodModel
    Name = QueryByOptionalId
    MethodType = Query
    SqlSource = TwoWaySql
    ReturnShape = List
    ElementTypeFullName = global::Smart.Data.Accessor.Tests.Models.DataEntity
    ConnectionPattern = ConnectionArg
    ConnectionParameterName = con
    BindMarker = '@'
    StaticSqlText = null                この時点ではSQLファイルを未解析

Parameters
    con: DbConnection / IsDbConnection = true
    id: int? / Direction = Input

QueryColumns
    Id   -> 列名 Id   / GetInt64
    Name -> 列名 Name / GetString
    Type -> 列名 Type / GetInt32
    Kind -> 列名 Kind / GetInt32 + DataTypeへのキャスト
```

#### 3.2 実行方法とSQLの取得方法を分ける

[MethodModel.cs](../Smart.Data.Accessor.Generator/Models/MethodModel.cs) の `MethodType` と `SqlSource` は別の軸になっている。

| 軸 | 決めること | 例 |
| --- | --- | --- |
| `MethodType` | コマンドをどう実行するか | `[Execute]` は `ExecuteNonQuery`、`[Query]` はリーダーから行を読む |
| `SqlSource` | コマンド本文とパラメータをどう準備するか | 2way SQL、`[DirectSql]`、`[Procedure]`、QueryBuilder |
| `ReturnShape` | 実行結果をどう呼び出し元へ渡すか | リスト、単一要素、`Task<T>`、列挙、リーダー |

たとえば `[Query]` と `[DirectSql]` の組み合わせは「SQLを文字列引数から受け取り、結果を行マッピングする」と読める。SQLの取得方法を変えても、接続管理や行マッピングを共用できる理由がここにある。実行種別の属性は明示が必要で、SQLソースの属性だけでは実行方法は決まらない。

#### 3.3 引数を「実行環境」と「データ」に分ける

メソッドの引数はすべてSQLパラメータになるわけではない。

| 引数の役割 | Modelでの表現 | 生成コードへの影響 |
| --- | --- | --- |
| `DbConnection` | `ConnectionArg` | 渡された接続からコマンドを作る |
| `DbTransaction` | `TransactionArg` | トランザクションの接続を使い、`cmd.Transaction`を設定する |
| 接続・トランザクション引数なし | `ConnectionPattern.None` | 注入されたプロバイダから接続を作る |
| `CancellationToken` | `IsCancellationToken` | 非同期APIへ渡す |
| SQLに渡す値 | `ParameterModel`の型・方向・DbType・サイズ・変換器など | `AddInParameter`などの呼び出しを決める |

通し例では、`con`は接続元であり、`id`がバインド対象の値になる。`id`が実際にパラメータとして使われる場所は、後からSQLの`/*@ id */`と結び付く。

#### 3.4 属性を、出力時の探索が不要な情報へ変える

属性のスコープもここで解決する。すべての属性が同じ優先順位ではないため、まず用途で分けると読みやすい。

| 設定 | 主な解決順 | 最終的に必要な情報 |
| --- | --- | --- |
| `[BindPrefix]`、`[Naming]` | メソッド → クラス → アセンブリ → 既定値 | バインド記号、列名などの命名規則 |
| `[TypeHandler]` | プロパティ・引数・`[return:]` → メソッド → クラス → プロファイル | 変換器の型、DB側の型、CLR側の型 |
| `[TypeMap]` | クラス → プロファイル | パラメータに適用する既定のDbType・サイズ |

値を渡すときの`[DbType]`、`[AnsiString]`、`[SqlSize]`、`[TypeHandler]`、`[TypeMap]`は、[ValueBindingResolver.cs](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs) が一つの優先順位で解決し、DbTypeの式・サイズ・enumの基底型・プロバイダ専用型・変換器を [ValueBindingInfo](../Smart.Data.Accessor.Shared/Helpers/ValueBindingInfo.cs) にまとめる。引数、POCOのプロパティ、SQLが参照する`引数.プロパティ`、標準Builderの列と値引数が同じ規則を使う。列や戻り値を読む側の変換器も同じクラスで探す。たとえば `IValueConverter<long, DateTimeOffset>` を実装する変換器を選んだ場合、読む側では「`GetInt64`して`FromDb`」、書く側では「`ToDb`してDBへ渡す」というコードへ変換できる。メンバーに直接付けた変換器は明示指定として型の整合性を検証し、外側のスコープでは対象CLR型に合うものを探す。

<a id="step-4"></a>

### 4. メソッドとSQL本文を結び付ける

読む場所: [AccessorModelBuilder.cs](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs) の `CompleteModel`、`BuildSqlMap`、`MakeSqlKey`、`ResolveSqlKey`。

宣言側のModelには「このメソッドのSQLが必要」という情報がある。SQL入力側には「ファイル名と本文」がある。両者の結合キーは基本的に **`クラス名.メソッド名`** である。

```text
ClassName = DynamicAccessor
Method.Name = QueryByOptionalId
             ↓
SQLキー = DynamicAccessor.QueryByOptionalId
             ↓
DynamicAccessor.QueryByOptionalId.sql の本文
```

名前解決には次の規則がある。

- `[MethodName("別名")]` があれば、その別名をメソッド名として使う。
- 完全一致を先に探し、存在しない場合だけ末尾の`Async`を除いた名前を探す。
- キーに名前空間や親パスを含めない。同じキーのファイルが複数あれば衝突として診断する。
- `[Sql]`、`[DirectSql]`、`[Procedure]`、QueryBuilderと対応SQLファイルの併存は検査する。複数のSQLソースから黙って一つを選ぶ方式ではない。

`CompleteModel` の役割は、単なるファイル選択にとどまらない。外部SQLを解析した結果の `SqlEmitCode` / `StaticSqlText` / `StaticParameterCode` / `Usings` / `OutputBindings` などを、元の`MethodModel`へ組み込む。ここで宣言の情報とSQLの情報が、一つの生成計画になる。

インラインの`[Sql]`も出力の形は同じになる。ただし本文の解析は前段で済んでおり、`CompleteModel`では対応ファイルとの併存などを確認する。この違いは、インラインSQLの解析エラーを文字列リテラル内へ位置付けるためのものである。

<a id="step-5"></a>

### 5. SQLを固定文字列・値・C#コードに分ける

読む場所: `BuildSqlEmitCode` → [SqlTokenizer.cs](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs) → [SqlTokenNormalizer.cs](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs) → [NodeBuilder.cs](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs)。

#### 5.1 SQL文法全体ではなく、コード生成に必要な境界を読む

```text
SQL本文
    ↓ Tokenizer / Normalizer
SQLの塊・空白・括弧・カンマ・コメント指示などのトークン
    ↓ NodeBuilder
固定SQL / パラメータ / 生の式 / C#コード / using のノード列
    ↓ NodeEmitter
SQLを組み立てるC#コード片
```

Tokenizerは、引用符の中身をSQLの塊として扱いながら、コメントや区切りを識別する。通常の行コメント・ブロックコメントは除去し、`/*+ ... */`のクエリヒントは残す。`Tokenize()`自体にも正規化があり、その後に`SqlTokenNormalizer.Normalize`が括弧周辺や連続する空白などを整理する。

`NodeBuilder`がほしいのは「SELECT句の構文木」ではなく、「出力へ固定文字列として残す範囲」と「C#として動かす範囲」の境界である。

#### 5.2 通し例をノード列で見る

通し例から得られる本文ノードは、次のように理解できる。

```text
SqlNode       "SELECT Id, Name, Type, Kind FROM Data "
CodeNode      "if (id != null) {"
SqlNode       "WHERE Id >= "
ParameterNode Name = "id", IsMultiple = false
SqlNode       " "
CodeNode      "}"
```

`/*@ id */0` の`0`が消えている点が重要である。`NodeBuilder.SkipToken`は、マーカー直後のダミー値を消費する。ダミーが括弧で始まる場合には、対応する閉じ括弧までを消費し、パラメータを複数値として記録する。

```text
/*@ id */0         → ParameterNode("id",  false)
/*@ ids */(1, 2)   → ParameterNode("ids", true)
/*# sort */Id      → RawSqlNode("sort")
```

複数値かどうかをここで決める根拠は、**ダミー値の括弧**である。ノード構築時に`IEnumerable<T>`の型を調べて決めるわけではない。生成された`AddInParameters`呼び出しに渡せる型かは、後のC#コンパイルにも関わる。

#### 5.3 各ノードが意味するもの

| ノード | SQL中の例 | 生成への意味 |
| --- | --- | --- |
| `SqlNode` | `WHERE Id >= ` | 文字列リテラルとして出力する |
| `ParameterNode` | `/*@ id */0` | SQL内のプレースホルダとDBパラメータを対で作る |
| `CodeNode` | `/*% if (...) { */` | 中身のC#をメソッド本文へ置く |
| `RawSqlNode` | `/*# sort */Id` | 式の値をSQL本文へ直接追加する |
| `UsingNode` | `/*!using Ns */`、`/*!helper Type */` | 生成ファイルの`using` / `using static`になる |

`if`専用の条件式ツリーや、WHERE句を管理する専用ノードはない。`CodeNode`はC#の断片で、本文は平らなノード列として保持される。波括弧の釣り合いは検証するが、C#の完全な意味検査は生成後のコンパイラが担う。WHEREやANDの配置も、SQLテンプレート側で成立するように書く。

<a id="step-6"></a>

### 6. ノードをSQL構築コードへ変える

読む場所: [NodeEmitter.cs](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs) の `Emit`、`BuildSqlEmitCode` の呼び出し側、[ExecuteHelper.cs](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs) のパラメータ追加処理。

#### 6.1 一つの値から、SQL側とコマンド側の二つを作る

`ParameterNode("id")`を出力するとき、Emitterはノードの出現順に`@p0`などの名前を振り、同じ名前を二か所へ出す。

```csharp
__sb.Append("@p0");
ExecuteHelper.AddInParameter(__cmd, "@p0", id);
```

前者はSQLの文字列、後者は`DbCommand.Parameters`への設定である。引数の値をSQLへ文字列として埋め込まず、DBへ渡す値として分離する。パラメータ名はC#引数名そのものではなく、マーカーごとに割り当てられる。同じ引数を複数回書いた場合も、それぞれが別の出現として処理される。

引数にDbType、サイズ、方向、変換器などの情報があれば、`BuildSqlEmitCode`がModelから取り出してEmitterへ渡す。Emitterがシンボルを読みに戻る必要はない。オブジェクト引数の直下のプロパティを指す`entity.Property`は、シンボルを読める段で解決した結果を`ParameterModel.MemberBindings`に持たせておき、Emitterは引数と同じようにenumキャストや変換器を反映する。2段以上の経路や式は、葉の型や属性を解析せず値をそのまま渡す。

#### 6.2 条件付きSQLはC#の条件付き処理になる

通し例のSQL構築部分は、概ね次の出力になる。

```csharp
__sb.Append("SELECT Id, Name, Type, Kind FROM Data ");
if (id != null)
{
    __sb.Append("WHERE Id >= ");
    __sb.Append("@p0");
    ExecuteHelper.AddInParameter(__cmd, "@p0", id);
    __sb.Append(" ");
}
```

SQL文字列の追加とパラメータの追加が同じ`if`の内側にある。そのため条件が偽なら、WHERE句もパラメータも追加されない。実行時にSQLコメントを読み直す処理は発生しない。

#### 6.3 静的SQLは、値が変わっても文字列を組み立て直さない

`NodeEmitter`は、動的に組み立てるコードと並行して、生成時に完成できるSQL文字列とパラメータ設定コードも蓄積する。

| 動的になる要素 | 理由 |
| --- | --- |
| `CodeNode` | 条件や処理によって出力される断片が変わる |
| `RawSqlNode` | 式の値がSQL本文の一部になる |
| 複数値の`ParameterNode` | 要素数によってプレースホルダ数が変わる |

これらがなければ、`StaticSqlText`と`StaticParameterCode`を使える。単一値のパラメータがあるだけなら静的SQLにできる。

```sql
SELECT Id, Name, Type, Kind FROM Data WHERE Id >= /*@ id */0
```

```csharp
__cmd.CommandText = "SELECT Id, Name, Type, Kind FROM Data WHERE Id >= @p0";
ExecuteHelper.AddInParameter(__cmd, "@p0", id);
```

ここでいう静的とは「値が定数」という意味ではなく、「SQLの文字列の形が呼び出しごとに変わらない」という意味である。`id`の値は毎回DBパラメータへ設定する。

#### 6.4 INリストと生の式は、実行時に本文が変わる

`/*@ ids */(1, 2)`は、概ね次の呼び出しになる。

```csharp
ExecuteHelper.AddInParameters(__sb, __cmd, "@p0", ids);
```

実行時に3要素が渡れば`(@p0_0,@p0_1,@p0_2)`と3個のDBパラメータを作る。空またはnullなら`(NULL)`を出す。件数が実行時に決まるため、このループだけはランタイムの共通ヘルパーが担当する。

要素の型にDbTypeやサイズの指定があれば、`AddInParameters`の引数に加える。enumのキャスト、プロバイダ専用型、変換器が要る要素では、要素ごとにパラメータを足すラムダ`static (__c, __n, __v) => ...`を渡す。

一方、`/*# sort */Id`は`__sb.Append(sort)`になる。こちらはSQLの識別子や句を組み立てるための生の挿入であり、DBパラメータのエスケープや引用は行わない。`/*@ ... */`と同じ値渡しだと考えず、許可した列名や方向などを選んで渡す用途として読む。

#### 6.5 SQL中の参照を補完検証する

`/*@ ... */`の参照のうち、引数名や取得済みのメンバー名だけでは判断できないものは`PendingReference`に残す。`CompleteModel`の後の`ResolveReferences`が`Compilation`を使い、アクセサのメンバー、型、拡張メソッドなどの名前を補完的に調べる。

この検証は、SQL中のC#式すべての完全な型検査ではない。特に、アクセサ内のいずれかのメソッドにSQL由来の`using`がある場合は、誤った未定義診断を避けるため保留参照の検査を通し、生成後のC#コンパイルへ任せる。`/*!using*/`の名前空間や`/*!helper*/`の型の存在も、最終的には生成された`using`行で検査される。

<a id="step-7"></a>

### 7. 生成計画からメソッド全体を組み立てる

読む場所: [AccessorSourceBuilder.cs](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs) の `Emit` → `EmitConstructor` / `EmitMethod` → `EmitInvocation`。

`NodeEmitter`が作るのはSQLとパラメータの準備部分である。`AccessorSourceBuilder`は、そこへ接続・コマンド・結果の処理を組み合わせて、宣言を満たすメソッド全体を作る。

#### 7.1 通し例の生成メソッド

次は、実際の`QueryByOptionalId`の生成コードを完全修飾と書式だけ整理した抜粋である。`__DataEntityOrdinals`と`__MapDataEntity`も同じクラス内に生成される。

```csharp
public partial IReadOnlyList<DataEntity> QueryByOptionalId(
    DbConnection con, int? id)
{
    if (con.State == ConnectionState.Closed) con.Open();
    using var __cmd = con.CreateCommand();

    var __sb = StringBuilderPool.Rent();
    try
    {
        __sb.Append("SELECT Id, Name, Type, Kind FROM Data ");
        if (id != null)
        {
            __sb.Append("WHERE Id >= ");
            __sb.Append("@p0");
            ExecuteHelper.AddInParameter(__cmd, "@p0", id);
            __sb.Append(" ");
        }
        __cmd.CommandText = __sb.ToString();
    }
    finally
    {
        StringBuilderPool.Return(__sb);
    }

    using var __reader = __cmd.ExecuteReader(CommandBehavior.SingleResult);
    var __list = new List<DataEntity>();
    if (__reader.Read())
    {
        var __o = __DataEntityOrdinals.__From(__reader);
        do
        {
            __list.Add(__MapDataEntity(__reader, in __o));
        }
        while (__reader.Read());
    }
    return __list;
}
```

このコードの各部分は、それぞれ別の入力情報から決まっている。

| 生成コード | 判断の根拠 |
| --- | --- |
| `con.Open()`、`con.CreateCommand()` | 接続引数がある |
| StringBuilderの借用と返却 | SQLに`CodeNode`があるため動的経路 |
| `if (id != null)` | SQL中のC#コード断片 |
| `AddInParameter(..., id)` | SQLのパラメータノードと引数Model |
| `ExecuteReader` | `MethodType.Query` |
| `List<DataEntity>`と読み取りループ | `ReturnShape.List`と要素型 |
| `__DataEntityOrdinals`、`__MapDataEntity` | `QueryColumns`とオブジェクト構築方式 |

StringBuilderは`CommandText`を確定した時点でプールへ返す。DB読み取りが完了するまで借り続ける構造ではない。

#### 7.2 接続を誰が所有するかで、コードの寿命が変わる

通し例の通常のQueryでは、受け取った`con`は必要なら開くが、生成メソッドでは破棄もクローズもしない。生成メソッドが作ったコマンドとリーダーを`using`で破棄する。

接続引数がないメソッドでは、アクセサのコンストラクタに`IDbProvider`が必要になり、メソッドが接続を作って破棄する。`[Provider]`があれば`IDbProviderSelector`を受け取り、名前で選んだプロバイダから接続を作る。`[Inject]`もコンストラクタ引数とフィールドへ変わる。生成コンストラクタのアクセス修飾子は`internal`である。

リーダーそのものを返す`[ExecuteReader]`は別の寿命を持つ。返す前に破棄できないため、[WrappedReader.cs](../Smart.Data.Accessor/Helpers/WrappedReader.cs)にコマンドと必要な接続の所有権を渡す。引数の接続を生成コードが開いた場合のクローズには`CommandBehavior.CloseConnection`も関係する。ここは`EmitReaderInvocation`と合わせて読む。

#### 7.3 戻り値の形は、制御フローの選択である

| 宣言の例 | 生成される制御フロー |
| --- | --- |
| `[Execute] int` / `void` | `ExecuteNonQuery`し、必要なら影響行数を返す |
| `[ExecuteScalar] T` | `ExecuteScalar`し、スカラー変換して返す |
| `[Query] IReadOnlyList<T>`など | 全行を`List<T>`に蓄える |
| Query系の単一エンティティ | 最初の行を変換し、行がなければ`default`を返す |
| `[Query] IEnumerable<T>` | `yield return`で行を逐次返す |
| `Task<T>` / `ValueTask<T>`の対応形 | `OpenAsync`、`Execute...Async`、`ReadAsync`などを使う |
| `[Query] IAsyncEnumerable<T>` | `ReadAsync`と`yield return`を組み合わせる |
| `[ExecuteReader] DbDataReader`など | 行マッピングをせず、ラップしたリーダーを返す |

`IEnumerable<T>`や`IAsyncEnumerable<T>`ではメソッド本文が列挙に伴って進むので、接続・コマンド・リーダーの寿命も列挙に結び付く。リストと同じ処理を実行して戻り値の型だけ変えているわけではない。

<a id="step-8"></a>

### 8. 結果の行をオブジェクトへ変える

読む場所: `AccessorModelBuilder.BuildColumnInfos` / `ClassifyColumnType` → `AccessorSourceBuilder.BuildMethodMappings` → `EmitOrdinalCacheStruct` / `EmitRowMapperMethod` / `BuildColumnReadExpression`。

#### 8.1 期待する列名と、実際の列番号を分ける

生成時には、`DataEntity.Name`を`Name`という列から`GetString`で読むことを決められる。しかし、その列が何番目に返ってくるかはDB実行後に分かる。そこで次の二段階に分ける。

```text
生成時のColumnInfo
    PropertyName = Name
    ColumnName = Name
    TypedReaderMethod = GetString
             ↓ 名前を照合するコードを生成

実行時のDbDataReader
    列0 = Kind, 列1 = Name, 列2 = Id, 列3 = Type
             ↓ __DataEntityOrdinals.__From(reader)
    Id = 2, Name = 1, Type = 3, Kind = 0
             ↓ 同じ列番号を各行に使う
    reader.GetString(o.Name)
```

`__From`は`reader.GetName(i)`で実際の列を走査し、生成済みの期待する列名と`OrdinalIgnoreCase`で照合する。列がなければ番号を`-1`にする。通し例では最初の`Read()`が成功した後に一度だけ解決し、それ以降の行では番号を再利用する。0行ならこの解決も行わない。

ここでいうOrdinalCacheは、クエリ間で共有する結果スキーマのキャッシュではない。**一度の読み取りで解決した列番号を、同じ結果の各行に使うためのstruct**である。

#### 8.2 行マッパーは、決まったAPIへの直接呼び出し

通し例のマッパーは次の形になる。

```csharp
private static DataEntity __MapDataEntity(
    DbDataReader reader, in __DataEntityOrdinals o)
{
    var entity = new DataEntity();
    if (o.Id >= 0)
        entity.Id = reader.IsDBNull(o.Id) ? default(long)! : reader.GetInt64(o.Id);
    if (o.Name >= 0)
        entity.Name = reader.IsDBNull(o.Name) ? default(string)! : reader.GetString(o.Name);
    if (o.Type >= 0)
        entity.Type = reader.IsDBNull(o.Type) ? default(int)! : reader.GetInt32(o.Type);
    if (o.Kind >= 0)
        entity.Kind = reader.IsDBNull(o.Kind)
            ? default(DataType)!
            : (DataType)reader.GetInt32(o.Kind);
    return entity;
}
```

通常の型は`GetInt64`、`GetString`などへ、enumは基底の値を読んでキャストするコードへ変わる。変換器が選ばれていれば`Converter.FromDb(...)`へ変わる。組み込みの型別APIがない場合は`ExecuteHelper.GetValue<T>`へフォールバックする。

行ごとにプロパティをReflectionで発見する必要はない。読み取りループもマッパーを直接呼び出し、行変換用のデリゲートを介さない。

#### 8.3 欠落列とDB NULLは異なる

| 状態 | 通常のset可能プロパティ | init / requiredやrecordの構築 |
| --- | --- | --- |
| 結果に列がない | 代入を省略し、プロパティ初期値を保つ | 初期化子やコンストラクタ引数に型に応じた`default`を渡す経路がある |
| 列はあるがDB NULL | 原則としてプロパティ型の`default`を代入する | 同様にDB NULLに対する値を計算して構築する |

たとえば`Name`の初期値が`string.Empty`でも、列があってDB NULLなら、通常経路では`null`が代入される。`[NotNullColumn]`はDBの制約を確認する属性ではなく、`IsDBNull`ガードを生成しない指定である。

recordの主コンストラクタでは、プロパティへ後から代入する代わりに`new T(Id: ..., Name: ...)`を生成する。無視された引数に宣言上の既定値があれば引数自体を省略するなど、C#のオブジェクト構築規則もModelへ取り込んでいる。`Ignored`や`RequiresInitOnlySet`は、その構築方法を出力側へ伝えるための情報である。

#### 8.4 専用コードを作れることを最適化に使う

`BuildMethodMappings`は「要素型・列情報・recordコンストラクタ経路」が等しいメソッド間で、序数structとマッパーを共有する。同じ型でも変換器などの列情報が違えば、別の組になる。

列名照合では、少数の名前は直接比較の列を、多数の名前はサンプリングハッシュで候補を絞る`switch`を生成する。現行の閾値は列名グループ数16で、適切なサンプリング位置を選べない場合は直接比較へ戻る。ハッシュだけでは一致を確定せず、最後は文字列比較を行う。

初読では、この最適化の内部よりも「列名集合は生成時に既知なので、それ専用の照合コードを作れる」と理解すればよい。`SkipLocalsInit`もこの一部で、設定とunsafeの許可があり、作業バッファを使う経路に適用される。

<a id="step-9"></a>

### 9. 生成コードをコンパイルへ戻す

読む場所: [DataAccessorGenerator.cs](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs) の `EmitAccessor` / `EmitRegistry` / `EmitRegistrations`、[RegistrationModelBuilder.cs](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs)。

`AccessorSourceBuilder.Emit`が作った文字列は、`SourceProductionContext.AddSource`で利用側のコンパイルへ追加される。通常のビルドでは、Generatorが利用者の`.cs`ファイルを書き換えるのではなく、同じ型の別の`partial`宣言を追加している。

| 出力 | 単位 | 含むもの |
| --- | --- | --- |
| アクセサの`.g.cs` | アクセサクラスごと | コンストラクタ、列番号struct、行マッパー、partialメソッドの実装 |
| `DataAccessorRegistryInitializer.g.cs` | アクセサ集合に対して1つ | ModuleInitializerによる生成ファクトリの登録 |
| `*.Registration.g.cs` | 登録メソッドの宣言クラスごと | `[DataAccessorRegistration]`を付けたpartialメソッドの実装 |

通し例のアクセサ出力名は `Smart_Data_Accessor_Tests_Accessors_DynamicAccessor.g.cs` となる。

レジストリには、サービス型、具象型、プロバイダ要否、`[Inject]`の依存型をまとめる。現行実装ではサービス型に最初の直接実装インターフェースを使い、なければ具象型を使う。ファクトリは必要な依存を取得してコンストラクタを直接呼ぶコードになる。SQLの解析とは別の出力だが、Modelにまとめた型情報を再利用している。

<a id="step-10"></a>

### 10. 変更時に再生成する範囲を絞る

読む場所: `DataAccessorGenerator.Initialize` と [PipelineCacheTests.cs](../Smart.Data.Accessor.Generator.Tests/PipelineCacheTests.cs)。

ここまで処理順に読んだ流れは、実際にはRoslynの増分パイプラインである。各段階の値が前回と等しければ、その結果を使う後段の処理を省ける。

```text
クラスのシンボル
    → Result<AccessorModel>             宣言由来の情報を値にする
    → SQL集合とCombine / CompleteModel
    → CompilationとCombine / ResolveReferences
    → 完成ModelをCollect               診断、重複、出力名衝突などを扱う
    → SelectMany                       出力対象をアクセサ単位へ戻す
    → 出力オプションとCombine
    → RegisterSourceOutput             アクセサごとのソース出力

出力対象Model
    → RegistryEntryへ射影 / Collect
    → レジストリと登録メソッドの出力
```

`record`だけでは配列の内容比較まで自動で望みどおりになるとは限らない。`EquatableArray<T>`を使うのは、メソッドや列の列挙結果を、要素の内容で比較可能にするためである。診断も`DiagnosticInfo`、位置も`LocationInfo`として運ぶ。これらの共通部品は`SourceGenerateHelper`パッケージ由来である。

読む際には、**再評価されることと、生成ファイルが再出力されることを区別する**。

- SQLは集合に`Collect`しているので、一つのSQL変更が複数アクセサの`CompleteModel`の再評価に波及し得る。ファイル単位の完全に独立した依存グラフではない。
- `ResolveReferences`は`CompilationProvider`と結合している。パイプライン全体がCompilation非依存というわけではない。
- 再評価してもModelが等しければ、後段の出力を省ける。シンボルを保持しないModelの等価性が、その境界になる。
- レジストリ向けには必要なフィールドだけへ射影するので、SQLだけの変化を登録コードの変化に持ち込まずに済む。

`WithTrackingName`の`AccessorClassResult`、`AccessorCompleted`、`Accessors`は、こうした段階をテストで追うための名前である。`PipelineCacheTests`では、無関係なソース追加で出力が変更扱いにならないことなどを確認している。

<a id="step-11"></a>

### 11. 診断を情報の流れとして読む

読む場所: [Diagnostics.cs](../Smart.Data.Accessor.Generator/Diagnostics.cs)、`AccessorModelBuilder`の各段階、`DataAccessorGenerator.SelectDiagnostics`。IDの一覧は [Diagnostics.md](../Diagnostics.md)。

診断は「最後にまとめて検査する処理」ではなく、それぞれの情報を最もよく知る段階で作られる。

| 段階 | その段階で分かる問題の例 |
| --- | --- |
| クラス・メソッドの解析 | partialでない、実行種別の重複、扱えない戻り値 |
| 引数・列・変換器の解析 | パラメータ方向の不整合、変換器の型不一致 |
| SQLファイルの解決 | 同じキーのファイルが複数、SQLがない、他のソース指定との併存 |
| SQLの解析 | コメントや引用符が閉じない、未知のpragma、C#ブロックの括弧不均衡 |
| 参照の補完検証 | 解決できないパラメータ名・メンバー名 |
| 出力の集約 | 生成ファイル名の衝突 |

`Result<AccessorModel>`はModelと診断の両方を運ぶ。診断の報告とソース出力は別の出力先へ接続されるため、「診断が1つあるとクラス全体の出力を止める」という単純な規則ではない。

無効な一部のメソッドは`FallbackSignatures`へ回され、`InvalidOperationException`を投げる最小のpartial実装を生成する。これは元のSDA診断に加えて「partial実装がない」というC#エラーが連鎖するのを減らすための構造であり、不正な宣言が実行可能になったことを意味しない。SQL解析エラーでは空のコード片を返してError診断を報告する経路もあるので、すべての失敗が同じフォールバックを通るわけではない。

ファイルSQLの解析診断は基本的に対応するメソッドの位置、インラインSQLは属性引数や対応付け可能なリテラル内の位置へ出る。DB方言としてSQLが妥当か、DBスキーマと整合するかは、これらの診断だけでは確定しない。

<a id="step-12"></a>

### 12. SQLの構築方法を差し替える経路

2way SQLの主経路を理解した後は、`EmitMethod`内の「SQLとパラメータを準備する部分」だけがどう差し替わるかを見る。

#### 12.1 QueryBuilderも同じGeneratorプロジェクトにある

[Builders/QueryBuilderGenerator.cs](../Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs) は、`DataAccessorGenerator`とは別の`IIncrementalGenerator`である。

```text
[Execute] + [Insert(typeof(Entity))] を持つメソッド
    ├─ DataAccessorGenerator
    │      接続・実行・戻り値を生成
    │      Insert__QueryBuilder(ref context, entity) を呼ぶ
    │
    └─ QueryBuilderGenerator
           属性とエンティティからINSERTの情報を得る
           Insert__QueryBuilderの本体を生成

    両方の出力を同じpartial classとしてコンパイル
```

生成器同士が互いの出力を読んで連続実行されることを前提にせず、**`{メソッド名}__QueryBuilder(ref BuilderContext, 値引数...)`という共通の契約**で接続している。値引数からは接続・トランザクション・CancellationTokenを除く。

Builder側では、[StandardModelBuilder.cs](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs) が`[Key]`、`[DatabaseManaged]`、`[Name]`などから操作ごとのModelを作り、[StandardSourceBuilder.cs](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs) がSQLとパラメータのコードへ変える。共通の型解析や出力部品は [Smart.Data.Accessor.Shared](../Smart.Data.Accessor.Shared) にあり、Generatorのcsprojからソースとしてリンクされる。

この経路は`.sql`をTokenizerへ渡す経路を通らない。SQLファイルを手で書く代わりに、属性と型情報からSQLの構造を決める別の入口である。

#### 12.2 DirectSqlとProcedure

| SQLソース | 取得する情報 | コマンド準備として生成する内容 |
| --- | --- | --- |
| `[DirectSql]` | SQL用のstring引数、その他の引数やPOCOのプロパティ | 受け取った文字列を`CommandText`へ設定し、値をパラメータ化 |
| `[Procedure]` | 手続き名、パラメータ方向、出力先 | `CommandType.StoredProcedure`、手続き名、入出力パラメータ |

`DirectSql`は、接続などを除いた最初の値引数がstringであることを検証し、その引数をSQLソースにする。これらの経路ではPOCO引数をプロパティ単位のパラメータへ展開するModelも作る。出力パラメータはハンドルを残し、Execute／ExecuteScalarの実行後に値を書き戻す。Procedureのスカラー戻り値は、影響行数とは別に、追加したReturnValueパラメータから取得する経路を持つ。

これらの詳細は、主経路の`ParameterModel`と`EmitInvocation`が分かった段階で、`EmitDirectSqlSetup` / `EmitProcedureSetup` / `EmitOutputWriteback`を追加で読むとつながる。

<a id="step-13"></a>

### 13. 実際のソースと生成物を往復する

#### 13.1 最初のソースリーディングで追う地点

| 順番 | ファイル・メソッド | ここで確認する問い |
| --- | --- | --- |
| 1 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs) | 何を入力として、どこで結合しているか |
| 2 | [Models/MethodModel.cs](../Smart.Data.Accessor.Generator/Models/MethodModel.cs) | 出力前に何を決めておく必要があるか |
| 3 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs) | 宣言からその決定事項をどう得るか |
| 4 | 同 `CompleteModel` / `BuildSqlEmitCode` | ファイル本文をどのメソッドへ渡すか |
| 5 | [NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs) | ダミー値が消え、何がノードとして残るか |
| 6 | [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs) | SQL文字列とDBパラメータをどこで対応付けるか |
| 7 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs) | SQL構築部分の前後に何が必要か |
| 8 | 同 `EmitInvocation` / `EmitRowMapperMethod` | 戻り値の形と列情報がどのコードになるか |
| 9 | `Initialize`へ戻る | Modelの等価性がどこで再出力を止めるか |

`AccessorModelBuilder`は大きいので、最初は通し例に当てはまる`Query`・`List`・`ConnectionArg`・`TwoWaySql`を選ぶ箇所を追い、Procedureや変換器の細部は後回しにすると流れを保ちやすい。

#### 13.2 生成されたソースを保存して見る

リポジトリのルートで以下を実行すると、通し例を含むテストプロジェクトの生成ソースを`obj`配下に保存できる。

```powershell
dotnet build Smart.Data.Accessor.Tests\Smart.Data.Accessor.Tests.csproj -c Release --no-incremental -p:EmitCompilerGeneratedFiles=true

rg --files --no-ignore Smart.Data.Accessor.Tests\obj -g '*DynamicAccessor*.g.cs'
```

`net11.0`構成では、通し例は次のパスに出る。

```text
Smart.Data.Accessor.Tests\obj\Release\net11.0\generated\
    Smart.Data.Accessor.Generator\
    Smart.Data.Accessor.Generator.DataAccessorGenerator\
    Smart_Data_Accessor_Tests_Accessors_DynamicAccessor.g.cs
```

ファイル内では、コンストラクタ → 序数struct → 行マッパー → 各メソッドの順に並ぶ。`QueryByOptionalId`だけでなく、`QueryByIds`と`QueryOrderBy`も続けて見ると、同じマッパーを共有しながらSQL構築部分が変わる様子を確認できる。

#### 13.3 テストから意図を確認する

| 読みたい概念 | 対応するテスト |
| --- | --- |
| コメント、ダミー値、トークン、ノードと出力 | [SqlPipelineTests.cs](../Smart.Data.Accessor.Generator.Tests/SqlPipelineTests.cs) |
| SQLファイルの名前解決とAsync省略 | [SqlFileResolutionTests.cs](../Smart.Data.Accessor.Generator.Tests/SqlFileResolutionTests.cs) |
| Modelからコードを出す境界 | [AccessorSourceBuilderTests.cs](../Smart.Data.Accessor.Generator.Tests/AccessorSourceBuilderTests.cs) |
| 実際の条件分岐・INリスト・生の式 | [DynamicSqlTests.cs](../Smart.Data.Accessor.Tests/DynamicSqlTests.cs) |
| 列の欠落、NULL、recordなどの結果変換 | [ColumnMappingTests.cs](../Smart.Data.Accessor.Tests/ColumnMappingTests.cs) |
| 無関係な編集と生成出力のキャッシュ | [PipelineCacheTests.cs](../Smart.Data.Accessor.Generator.Tests/PipelineCacheTests.cs) |

[GeneratorTestHelper.Run](../Smart.Data.Accessor.Generator.Tests/GeneratorTestHelper.cs)は、現行実装では`VerifyCompiles()`を使い、GeneratorがError診断を出していないケースの生成コードもコンパイル検証する。診断取得用の`GetDiagnostics`は別経路である。生成テキストの検査と、Mock接続で`CommandText`や結果を確認する機能テストを対応付けると、コードの形と実行時の意味を両方確認できる。

生成器と実行時のテストは、それぞれ次のコマンドで実行できる。

```powershell
dotnet run --project Smart.Data.Accessor.Generator.Tests\Smart.Data.Accessor.Generator.Tests.csproj -- --progress off
dotnet run --project Smart.Data.Accessor.Tests\Smart.Data.Accessor.Tests.csproj -c Release -- --progress off
```

ソースを追うときは、「この分岐はどの入力情報で決まり、生成されるC#のどの違いを生むか」を、Modelと生成ファイルの間で確かめていく。

<a id="pipeline"></a>

## 詳細編1: パイプライン、出力の集約、登録コード

[全体目次へ](#contents)


この章では `DataAccessorGenerator.cs` を上から読み、Roslynに登録する処理と、そのコールバックから呼ばれるメソッドを対応付ける。ソースリンクの`L`は基準コミットでの宣言開始行である。

<a id="pipeline-section-1"></a>

### 1. 呼び出し関係には三つの種類がある

このGeneratorを読む際には、次の関係を区別する必要がある。

| 関係 | 例 | 実行されるタイミング |
| --- | --- | --- |
| 通常のメソッド呼び出し | `EmitAccessor` → `AccessorSourceBuilder.Emit` | Generatorがソース文字列を作るとき |
| パイプラインへのコールバック登録 | `Select`に`CompleteModel`を呼ぶラムダを渡す | Roslynが入力の変更を評価するとき |
| 呼び出しコードの生成 | `EmitMethod`が`ExecuteReader(...)`を文字列へ書く | その文字列をコンパイルしたアプリの実行時 |

`Initialize`内の記述順を、そのまま実行時のコールスタックとして読むと混乱する。`Initialize`は計算の依存関係を登録し、Roslynが必要な段階を評価する。さらに、生成文字列に含まれる`ExecuteReader`はGenerator自身によるDBアクセスではない。

<a id="pipeline-section-2"></a>

### 2. Initializeで登録する全経路

入口: [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26)。

**呼び出し元:** Roslyn。**入力:** IncrementalGeneratorInitializationContext。**結果:** 入力providerと出力コールバックの登録。戻り値はなく、SQLの実行も行わない。

```mermaid
flowchart TD
    Config[AnalyzerConfigOptionsProvider] --> Opt[SelectOption]
    Opt --> OptDiag[オプション診断の報告]
    Opt --> Options[OptionModel]
    Compilation[CompilationProvider] --> Unsafe[AllowUnsafeだけを抽出]
    Options --> EmitOptions[出力用OptionModel]
    Unsafe --> EmitOptions
    SQL[AdditionalTextsProvider] --> SqlSet[ファイル名と本文へ射影・Collect]
    Options --> SqlSet
    Syntax[DataAccessor属性の意味解析] --> Class[BuildClassResult]
    Class --> Complete[CompleteModel]
    SqlSet --> Complete
    Complete --> References[ResolveReferences]
    Compilation --> References
    References --> All[Collect]
    All --> Selection[SelectAccessors・SelectMany]
    All --> Diagnostics[SelectDiagnostics・ReportDiagnostics]
    Trees[アクセサ宣言のSyntaxTree集合] --> Diagnostics
    Selection --> Emit[EmitAccessor]
    EmitOptions --> Emit
    Selection --> Entry[CreateRegistryEntry・Collect]
    Entry --> Registry[EmitRegistry]
    Registration[登録属性のBuildMethodResult・Collect] --> Register[EmitRegistrations]
    Entry --> Register
    RegistrationTrees[登録宣言のSyntaxTree集合] --> Register
```

この図の矢印はデータ依存である。たとえば`CompleteModel`と`ResolveReferences`は別の`Select`で、後者だけがCompilationを受け取る。

ソース上のローカル変数を次の表と照合すると、長いCombineの組をほどいて読める。

| 変数 | 流れる値の単位 | 次の読み先 |
| --- | --- | --- |
| optionResultProvider / optionProvider | 診断付きオプション／オプションだけ | SQLのフォルダ選択、出力設定 |
| allowUnsafeProvider / emitOptionProvider | bool／実際に出力へ使うOptionModel | EmitAccessor |
| sqlFiles | 対象SQLの名前と本文の集合一つ | 各アクセサのCompleteModel |
| classResults | 宣言を解析したResultがアクセサごとに一つ | SQL集合とCombine |
| completed | SQL補完と参照解決を終えたResultがアクセサごとに一つ | Collect |
| collected | 全アクセサのResultの集合一つ | 診断集約、名前衝突の検査 |
| accessors | 出力対象として選ばれたAccessorModelの列 | アクセサ単位のEmit、登録用の縮約 |
| treeProvider | 診断を載せる現在のSyntaxTree集合 | ReportDiagnostics |
| registryEntries | コンストラクタと登録先の情報の集合 | 初期化子、明示DI登録 |
| registrationMethods | 登録メソッドの解析Resultの集合 | EmitRegistrations |

`pair.Left`と`pair.Right`は直前のCombineの入力に対応する。`completed`という変数にはCompleteModelだけでなくResolveReferencesの結果が入ること、`accessors`へ戻す前に一度全件を集めることが読み取りの要点である。

<a id="pipeline-section-2-1"></a>

#### 2.1 オプション経路

[SelectOption](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L121)の入力は`AnalyzerConfigOptionsProvider`、出力は`Result<OptionModel>`である。

1. `build_property.SmartDataAccessor_SqlFolder`を読む。空なら既定`Sql`。
2. `SmartDataAccessor_SkipLocalsInit`を共通の`TryGetValue<bool>`で読む。未指定なら既定`true`、解釈不能ならSDA0012と既定値。
3. 診断を独立して報告し、値だけを後段へ流す。
4. Compilationから抽出した`AllowUnsafe`とANDを取り、実際の出力用`SkipLocalsInit`を決める。

このANDが必要なのは、属性を出すだけでも利用側のコンパイラ設定に関わるからである。SQLフォルダ選択にunsafe情報は必要ないので、元の`optionProvider`と`emitOptionProvider`を分けている。

<a id="pipeline-section-2-2"></a>

#### 2.2 SQL入力経路

`.sql`の拡張子を持つAdditionalTextを、`(FullPath, Path, Text)`へ変換する。`Path`は拡張子を除いたファイル名である。親フォルダ名が設定と一致するものだけを残し、後段では`(Path, Text)`の集合にする。

ここでフルパスを捨てるため、SQLの結合キーはフォルダではなくファイル名になる。同じ名前のファイルが複数の対象フォルダにある場合の診断は、後の`BuildSqlMap`が扱う。

<a id="pipeline-section-2-3"></a>

#### 2.3 宣言と完成Modelの経路

`ForAttributeWithMetadataName`は、型が解決された`DataAccessorAttribute`の対象を取得する。構文フィルターはclassとrecordを許すが、recordを生成可能と認める意味ではない。`BuildClassResult`でクラス種別の診断を出せるように拾う。

```text
GeneratorAttributeSyntaxContext
    → BuildClassResult
Result<AccessorModel> + SQL集合
    → CompleteModel
Result<AccessorModel> + Compilation
    → ResolveReferences
Result<AccessorModel>の集合
    → 診断集約 / 出力対象選択
```

`AccessorClassResult`、`AccessorCompleted`、`Accessors`は`WithTrackingName`で付けた観測名であり、別の処理クラス名ではない。

<a id="pipeline-section-3"></a>

### 3. 出力対象の選択と名前衝突

読む順: [SelectAccessors](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L154) → [FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173) → [GetHintName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L148)。診断側は [SelectDiagnostics](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L168)。

| メソッド | 入力 → 出力 | 判断の意味 |
| --- | --- | --- |
| `GetHintName` | Model → `.g.cs`用の名前 | namespaceが空なら`global`という要素を使う |
| `GetClassName` | namespaceとclass → 表示名 | 診断・ソートに使う完全名を作る |
| `FindHintNameCollisions` | 全Result → 衝突したhint名と診断の辞書 | 大文字小文字だけ違う出力名の衝突を検出する |
| `SelectAccessors` | 全Result → 出力するModelの列 | 値のあるResultを選び、衝突対象と同一hint名の重複を除く |
| `SelectDiagnostics` | 全Result → 診断の列 | 各段階の診断とhint名衝突をまとめて重複除去する |

衝突処理を細かく見ると、二種類の比較器がある。`firsts`は`OrdinalIgnoreCase`で先行名を探し、衝突辞書と出力済み集合は`Ordinal`で扱う。名前をOrdinal順に並べてから比較し、大小のみ異なる後続名を衝突として記録する。完全に同じhint名は`emitted.Add`が出力を一度にする。単純な「重複なら両方とも消す」処理ではない。

診断には元ソースの位置が必要だが、ModelにSyntaxTreeを保持したくない。そこで`ForAttributeWithMetadataNameSyntaxTrees`から現在のツリー集合を別経路で取得し、`LocationInfo`を持つ診断の報告時に結合する。

<a id="pipeline-section-4"></a>

### 4. アクセサのAddSource境界

[EmitAccessor](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L140)は、完成したModelと出力オプションを [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70)へ渡し、返った文字列をUTF-8の`SourceText`にして`AddSource`する。

```text
AccessorModel
    → AccessorSourceBuilder.Emit(model, option)
    → string（partial class全体）
    → SourceText
    → context.AddSource(hintName, source)
```

ここから先では、利用側のC#コンパイラが元のpartial宣言と生成されたpartial実装を結合する。`EmitAccessor`はSQL本文や型シンボルを調べない。その仕事をModel構築側へ済ませてあることが、この短いメソッドの前提である。

<a id="pipeline-section-5"></a>

### 5. レジストリ初期化子の生成

呼び出し関係:

```text
出力対象AccessorModel
    → CreateRegistryEntry
    → Collect
    → EmitRegistry
        → EmitRegistryInitializer
            → EnumerateDependencyTypes
```

[CreateRegistryEntry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L196)は、SQLや列を捨てて、登録に必要な情報だけへ縮約する。

| RegistryEntryの情報 | 取得元 | 出力での用途 |
| --- | --- | --- |
| `Namespace` | アクセサの名前空間 | 登録メソッドの絞り込み |
| `ServiceTypeName` | 最初の直接実装インターフェース、なければ具象型 | `Register<T>` / `AddSingleton<T>`のT |
| `ConcreteTypeName` | namespaceとclass名 | `new Concrete(...)` |
| `RequiresProvider` / `MultiProvider` | 接続生成の要否、Provider名の有無 | 依存型を選ぶ |
| `InjectTypeFqs` | Injectsの型 | コンストラクタ引数を解決する |

[EmitRegistry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L210)は0件なら何も出さない。1件以上なら [EmitRegistryInitializer](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L227)がModuleInitializer付きクラスを生成する。

```csharp
// 説明用: サービス型がIExampleAccessorである場合の生成形
DataAccessorRegistry.Register<IExampleAccessor>(
    static provider => new ExampleAccessor(
        (IDbProvider)provider.GetService(typeof(IDbProvider))!));
```

`GetService`は生成コードに書かれる呼び出しである。Generator実行中にDIコンテナを操作しているわけではない。

[EnumerateDependencyTypes](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L259)は、プロバイダを先頭、Injectを後ろに返す。この順序は`EmitConstructor`が生成するコンストラクタの引数順と一致する必要がある。Provider名の文字列自体はコンストラクタ引数ではなく、実行メソッド内の`GetProvider("name")`に埋め込まれる。

<a id="pipeline-section-5-1"></a>

#### 5.1 登録されたファクトリが使われる場所

横に開く: [DataAccessorRegistry](../Smart.Data.Accessor/DataAccessorRegistry.cs#L8)。ここは実行時のコードである。

```text
生成ModuleInitializer
    → Register<TService>(factory)
    → Factories[typeof(TService)] = factory

利用側のCreate(serviceType, provider)
    → Factories.TryGetValue
    → factory(provider)
    → 生成されたコンストラクタを呼び、アクセサを返す
```

Factoriesが保存するのはインスタンスではなく構築デリゲート。同じ型へのRegisterは辞書の値を置き換え、Createは見つけたデリゲートを呼ぶ。ここ自体にSingletonキャッシュはない。前節の縮約ModelにSQL本文が不要なのは、レジストリの役割が「どのコンストラクタを、どの依存で呼ぶか」の保存だからである。

[EnsureRegistered](../Smart.Data.Accessor/DataAccessorRegistry.cs#L28)は、指定アセンブリのModuleInitializerをRunModuleConstructorで実行し、遅延ロードされたアクセサの登録を確定させる。登録済みならモジュール初期化は再実行されない。RegisteredServiceTypesは登録された型のスナップショット、Createで型が未登録ならInvalidOperationExceptionとなる。

後述のDataAccessorRegistration経路はIServiceCollectionへAddSingletonを直接出力するため、インスタンスのライフタイムはDIコンテナ側の契約になる。両方にファクトリが登場しても、保存先と呼び出す主体は異なる。

<a id="pipeline-section-6"></a>

### 6. DataAccessorRegistrationの宣言解析

この経路は、前節のDataAccessorRegistryへのファクトリ保存とは別に、IServiceCollectionへ登録するpartialメソッドを作る。

別の入口: [RegistrationModelBuilder.BuildMethodResult](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L17) → [IsValidDefinition](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L87)。

ここで作るのはDBアクセスメソッドではなく、`IServiceCollection`に登録するpartial拡張メソッドのModelである。

`IsValidDefinition`はstatic、partial定義、実装部なし、拡張メソッド、非ジェネリックメソッド、引数1つ、引数と戻り値が`IServiceCollection`、トップレベルの非file-local包含型を確認する。nullable注釈の有無を登録対象の型の違いにはしない。

検証に失敗しても、partial実装を供給可能な包含型・宣言なら`IsFallback = true`のModelを作る。供給できない形ではModelなしを返す。診断を出すことと、余分なpartial未実装エラーを避けることを別に扱うためである。

属性が複数ある場合、Namespaceフィルターは和集合になる。未指定または空の指定が一つでもあれば`RegisterAll = true`になる。`ServicesExpression`には引数名のC#識別子エスケープと、必要ならnull免除演算子を含め、出力側がそのまま式として使えるようにする。

<a id="pipeline-section-7"></a>

### 7. 登録メソッドの出力

```text
EmitRegistrations
    ├─ Resultの診断を報告
    ├─ Modelをnamespace・包含classでグループ化
    ├─ 出力名の衝突を検査
    └─ EmitRegistrationClass
         └─ EmitRegistrationMethod
              ├─ IsRegistrationTarget
              └─ EnumerateDependencyTypes
```

- [EmitRegistrations](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L273): 有効Modelをまとめ、具象型名順・クラス名順の出力にする。登録宣言クラスごとに`.Registration.g.cs`を追加する。
- [EmitRegistrationClass](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L330): ヘッダー、namespace、partial classの外枠を作り、各登録メソッドを委譲する。
- [EmitRegistrationMethod](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L364): fallbackならthrow。通常は対象アクセサごとの`AddSingleton<Service>(services, factory)`と`return services`を出す。対象0件ならSDA0602を報告する。
- [IsRegistrationTarget](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L409): 全件指定、名前空間完全一致、または`filter + "."`で始まる子名前空間を認める。`A.B`は`A.BC`に一致しない。

通常のレジストリ経路は`GetService(typeof(T))`、Microsoft DIの登録メソッドは`GetRequiredService<T>`を出す。どちらも同じ依存型列から、各APIに合うファクトリ式を作る。

<a id="pipeline-section-8"></a>

### 8. 増分処理の読み方を確認する

`Collect`は集合全体を一つの値にし、`SelectMany`は再び個々のアクセサへ戻す。このため「アクセサ別に出力する」ことと「すべての中間処理がアクセサ別に完全独立している」ことは同じではない。

特にSQL集合とCompilationは広い入力である。これらの変更で再評価が走っても、結果のrecord / EquatableArrayが前回と等しければ、後段を変更扱いにしない。読むべきキャッシュ境界は、シンボルの参照同一性ではなく、**生成に必要な決定事項の値等価性**である。

この章を読み終えた時点では、`Initialize`の各`RegisterSourceOutput`について「診断／アクセサ／レジストリ／登録メソッドのどれを出すか」「どのProviderの値が変わると影響するか」を説明できればよい。次章で`BuildClassResult`の中に入る。

<a id="model"></a>

## 詳細編2: 宣言から生成計画を作る

[全体目次へ](#contents)


中心は `AccessorModelBuilder.cs`。この章はシンボルから情報を取る部分を扱い、同じファイル内のSQL解析・参照補完は次章で扱う。Modelの全フィールドは [データ構造の参照表](#reference) にまとめる。

<a id="model-section-1"></a>

### 1. BuildClassResultの入口と返却

[BuildClassResult](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L56)は`GeneratorAttributeSyntaxContext`から、`TargetNode`を構文、`TargetSymbol`を型の意味情報として取り出す。

```text
BuildClassResult(context)
    型シンボルがない                → Modelなし
    partialでない                  → SDA0001
    static / abstract / record等    → クラス種別の診断
    入れ子                         → 入れ子禁止の診断
    ジェネリック                   → ジェネリック禁止の診断
    それ以外                       → BuildAccessorModel(...)
    最後にModelと診断をResultに包む
```

先頭のif/else-ifは「生成されるpartial classの外枠を安全に定義できるか」の検査である。戻り値の型やSQL本文に入るより前に、クラス単位の前提を確定する。

<a id="model-section-2"></a>

### 2. BuildAccessorModelを七つの区間で読む

[BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)は大きな一つのメソッドだが、扱う情報は次の順で変わる。以下の区間名は本書の見出しであり、実装上のメソッド名ではない。

**呼び出し元:** BuildClassResult。**入力:** 診断リスト、クラスのINamedTypeSymbol、現在のCompilation。**戻り値の宣言型:** AccessorModel?。**追加の出力:** 渡されたリストへ追加するDiagnosticInfo。ファイル方式のSQL本文はまだ入力にないため、そのメソッドのSQL構築コードは後段へ残す。インラインSQLだけはこの段階で解析する。

このメソッドの成功は「診断がゼロ」を意味しない。生成可能なメソッド、正常なModelを作れなかったpartial宣言のfallback、クラス依存を同じAccessorModelへ集める。後段はModelの有無と診断の有無をそれぞれ見る。

| 区間・主なソース行 | 集める情報 | この区間を抜けると決まること |
| --- | --- | --- |
| [321行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321): クラス共通設定 | assembly/class属性、プロファイル、TypeMap | 各メソッドが引き継ぐ既定値 |
| [351行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L351): メソッド選別と属性分類 | partial状態、実行属性、SQLソース属性 | 対象メソッド、実行種別、ソース選択 |
| [578行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L578): 引数と命名 | 引数型、属性、メンバー候補 | ParameterModel、実際に用いる命名規則 |
| [726行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L726): 接続・戻り値・列 | 接続引数、戻り値型、エンティティ | ConnectionPattern、ReturnShape、QueryColumns |
| [864行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L864): 出力・スカラー・SQL | 方向、SQL引数、変換器、インラインSQL | OutputBindings、SQLコード片、MethodModel |
| [1096行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1096): 未処理宣言の回収 | handledに入らなかったpartial宣言 | FallbackSignatures |
| [1111行付近](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1111): クラス依存の確定 | Inject、Provider、設定の妥当性 | コンストラクタと登録に必要なAccessorModel |

概念上の呼び出し木は次のようになる。`BuildAccessorModel`自身に書かれている属性ループも区間として表している。

```text
BuildAccessorModel
    ├─ ResolveBindMarker / ReportInvalidNamingValue
    ├─ MappingAttributeHelper.ResolveProfile / BuildTypeMapLookup
    ├─ CollectInjectNames
    ├─ 各メソッド
    │    ├─ HasDataMethodAttribute / IsQueryBuilderAttribute
    │    ├─ 各引数のParameterModel構築
    │    │    ├─ ValueBindingResolver.ResolveWithElement → ValueBindingDiagnostics.Report
    │    │    ├─ IsPocoParameter → BuildPocoProperties
    │    │    ├─ CollectMemberNames → AddMemberNames
    │    │    └─ CollectImplicitNames / BuildMemberBindings（2way SQLのPOCO引数）
    │    ├─ ClassifyReturn → IsDisallowedReturnType / IsReaderType / IsListLike
    │    ├─ IsValidExecuteReturn
    │    ├─ BuildColumnInfos → ClassifyColumnType / ValueBindingDiagnostics.ResolveConverter
    │    ├─ PocoOutputBindings
    │    ├─ ValueBindingDiagnostics.ResolveConverter（スカラー戻り値）
    │    ├─ CreateSqlOffsetLocationFactory → BuildSqlEmitCode（inlineのみ）
    │    └─ GetImplementationSignature → MethodModel
    ├─ HasUserDeclaredFieldOrProperty / IsLikelyResolvableInjectType
    └─ AccessorModel
```

<a id="model-section-3"></a>

### 3. クラス共通の既定値を先に作る

[ResolveBindMarker](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L285)は対象属性からcharを返し、指定がなければnullを返す。既定`@`をすぐ返さないのは、外側スコープへフォールバックする余地を残すためである。メソッド側で`method ?? class ?? assembly ?? '@'`を完成させる。

`NamingAttributeHelper.Resolve`も同様に未指定をnullで表す。[ReportInvalidNamingValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L299)は未定義値をSDA0005へ、[ReportUndefinedEnumValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L312)は他の対象enum値を共通診断へ変換する。値の採用と診断の作成を分離している。

`MappingAttributeHelper.ResolveProfile`は`[ExecuteConfig(typeof(P))]`のPを取得し、`BuildTypeMapLookup`はclassを先、profileを後に収集する。同じCLR型は先勝ちなので、class指定がprofileより優先される。プロファイルの妥当性検査はメソッド解析後のクラス属性ループにもある。「参照先を見つける」と「その宣言が正しいか検査する」は別工程である。

<a id="model-section-4"></a>

### 4. メソッドを選び、二つの属性群に分類する

[HasDataMethodAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2333)は、対象属性が付いているかを判定する補助である。通常のヘルパーメソッドは無視する一方、データアクセス属性付きの非partialメソッドには診断を出す。すでにユーザーのpartial実装があれば、その実装に重ねて生成しない。

属性ループでは次を別々の変数に蓄える。

| 属性の意味 | 一時情報 | 最終情報 |
| --- | --- | --- |
| 実行方法 | `methodType`、`executionKindCount` | MethodType |
| SQLの取得方法 | `builder`、`procedureName`、`isDirectSql`、`inlineSql` | SqlSourceとソース固有フィールド |
| ファイル別名 | `sqlAlias` | SqlAlias |
| リーダー設定 | `readerBehavior` | ReaderBehavior |

`QueryAttribute`と`QueryFirstAttribute`は両方`MethodType.Query`になる。単一行かリストかという最終的な形は、さらに戻り値の型から決まる。

[IsQueryBuilderAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2371)は属性クラスの基底型をたどる。標準のInsert等だけを名前列挙するのではなく、QueryBuilderAttribute派生であれば、規約名`{Method}__QueryBuilder`を記録する。別Generatorが出すヘルパーの本体をこの段階で探す必要はない。

実行種別がない、複数ある、SQLソースが競合する、`ReaderBehavior`をExecuteReader以外へ付ける、といった場合は早期にそのメソッドの処理を抜ける。診断を追加しても処理を継続するケースもあるので、`diagnostics.Add`だけでなく直後の`continue`の有無を見る。

DirectSqlでは、接続・トランザクション・CancellationTokenを除いた**最初の値引数がstringか**を先に確認する。後段の「最初のstring引数を選ぶ」だけを見て、前にint引数を置けると解釈しないこと。

<a id="model-section-5"></a>

### 5. ParameterModelの構築

引数のSelectラムダは、「C#で受け取る型」と「DBへ渡す表現」の差を解決する場所である。

<a id="model-section-5-1"></a>

#### 5.1 DbType・方向・変換器の決まり方

1. `[Direction]`を読み、RoslynのRefKindをモデル用enumへ移す。
2. 接続等の構造引数を除き、[ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140)で値の束縛`Binding`と、コレクションなら要素の束縛`ElementBinding`を作る。見つかった問題は [ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)が診断にする。
3. Procedure/DirectSqlの対象POCOを展開し、SQL参照検査用のメンバー名を取得する。2way SQLのPOCO引数では、暗黙の参照の候補とプロパティごとの束縛も作る（[§5.2](#model-section-5-2)）。

[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17)は、一つの値について次の順で決める。

| 順 | 読むもの | 決まること |
| --- | --- | --- |
| 1 | `[DbType]`、`[DbType<TEnum>]`、`[AnsiString]`、`[SqlSize]` | DbTypeの式、プロバイダ専用型、サイズ。`[AnsiString]`はほかにDbTypeの指定がないときだけ効く |
| 2 | メンバーの`[TypeHandler]`、なければmethod → class → profile | 変換器（[§8](#model-section-8)） |
| 3 | class/profileの`[TypeMap]` | DbType・プロバイダ専用型・変換器のどれもないときの既定のDbType。サイズは`[SqlSize]`がなければTypeMapの値 |
| 4 | Output/InputOutputの値 | DbTypeもプロバイダ専用型もなければ、変換器のTDb、なければ値の型から [InferDbTypeExpression](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L269)で推論する |
| 5 | 値の型 | 変換器がなければenumの基底型。`Nullable<T>`かどうか |

`[DbType]`と`[DbType<TEnum>]`の併用、未定義のDbType値、対応表にないTEnum、変換器の誤りは、診断ではなく問題のリストに積む。どの診断IDにするかは呼び出し側が決める（[§8](#model-section-8)）。

引数、POCOのプロパティ（[§9](#model-section-9)）、`引数.プロパティ`の束縛（[§5.2](#model-section-5-2)）、標準Builderの列と値引数（[詳細編5 §4](#builders-section-4)）は、どれもこの`Resolve`を通る。経路ごとに違うのは、OUTとして推論するかと、問題をどの診断にするかである。

[ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140)は、入力の値がstringと`byte[]`以外のコレクションなら、[GetElementType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L201)で得た要素型も同じ属性で解決する。INリストは要素の束縛を使う（[詳細編3 §6.2](#sql-section-6-2)）。明示した変換器のTClrの不一致は、値と要素のどちらにも合わないときだけ報告する。

[TryGetProviderDbType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L232)は、プロバイダenumの型名を「DbParameter派生型・設定プロパティ名」へ変換する対応表である。SqlDbType、2種類のMySQLプロバイダ、Npgsql、Oracleを扱う。`System.Data.DbType`なら通常のDbTypeの式として扱う。

```text
[DbType<NpgsqlDbType>(...)]
    → Binding.Provider.ParameterTypeFullName = global::Npgsql.NpgsqlParameter
    → Binding.Provider.PropertyName = NpgsqlDbType
    → Binding.Provider.ValueExpression = enum値のC#式
    → 出力時に ((NpgsqlParameter)parameter).NpgsqlDbType = ...
```

<a id="model-section-5-2"></a>

#### 5.2 SQL参照の候補を値として保持する

[CollectMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1266)は型・基底型・インターフェース、型パラメータなら制約型を調べ、[AddMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1284)でアクセサから参照可能なフィールド・プロパティ・イベント名を集める。メソッド呼び出しは後段の参照補完へ回す。

ここで保存するのはメンバーのシンボルでなく名前の集合である。`/*@ args.Id */`の最初のメンバーを、SQL段階がCompilationなしで確認するための事前情報になる。式全体の型付けや多段のメンバーアクセスをすべて確定するものではない。

2way SQLのPOCO引数では、さらに二つを値として残す。

[CollectImplicitNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1311)は、引数名を省いた`/*@ Name */`の候補になるプロパティ名を集める。アクセサから読めないもの、[CollectInjectNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1296)が集めたInject名、メソッドの位置で同名のフィールド・プロパティ・ローカル変数・引数などが見えるものは除く。名前がメソッドや型とだけ重なるものは`/*@ Name.Member */`の根にも使える。同名の型があれば [EnumerateStaticMemberPaths](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1363)で`型名.静的メンバー`の経路を集め、`/*@ Name.Member */`がその静的メンバーを指すときは候補にしない。

[BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295)は、アクセサから読めるプロパティごとに`ResolveWithElement`を呼び、束縛か問題があるものだけを`MemberBindings`へ残す。問題はこの時点で診断にしてプロパティごとに持たせ、SQLがそのプロパティを参照したときだけ報告する（[詳細編3 §7](#sql-section-7)）。

<a id="model-section-6"></a>

### 6. 接続方式・戻り値・実行の整合性

接続方式はtransaction引数を先に調べ、なければconnection、どちらもなければprovider方式を選ぶ。`ConnectionPattern.None`のNoneは「接続不要」ではなく「接続に使う引数がない」を意味する。

[ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591)は型を制御フローの分類へ変える。

| 入力型の群 | ReturnShape | 保存する型 |
| --- | --- | --- |
| void | Void | なし |
| Task / ValueTask | Task / ValueTask | なし |
| List / IList / IReadOnlyListのT | List | 要素型T |
| Task / ValueTaskで包んだ上記リスト | TaskList | 要素型T、元の戻り値型は別フィールド |
| IEnumerableのT | IteratorEnumerable | 要素型T |
| IAsyncEnumerableのT | AsyncEnumerable | 要素型T |
| ReaderとTask/ValueTaskで包んだReader | Reader / TaskReader / ValueTaskReader | reader型 |
| その他のTとTask/ValueTaskのT | Scalar / TaskScalar / ValueTaskScalar | T、マッピング候補の型情報 |

[IsListLike](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1755)は許可されたリスト型を識別する。[IsReaderType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1571)はDbDataReader継承、IDataReader自体とその実装を調べる。[IsDisallowedReturnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1724)は配列、Memory系、ImmutableArray、HashSet、Tuple系、匿名型など、専用に除外する型を先に弾く。

分類できたことは、その属性で利用できることと同義ではない。[IsValidExecuteReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1529)はExecuteをint/voidとその非同期形へ制限する。Queryでは`BuildColumnInfos`で読める列が最低1つあるかをさらに調べる。ExecuteReaderにもreader形の検証がある。

[IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2385) / [IsReaderShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2390)は、方向や非同期APIに関わる検証で用いる集合判定である。SourceBuilder側にも同名の判定があるが、こちらは宣言の妥当性、向こうはコードの選択に使う。

<a id="model-section-7"></a>

### 7. エンティティからColumnInfoを作る

[BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)には通常オブジェクトとrecord主コンストラクタの二経路がある。

共通の入口は`EntityPropertyHelper.GetInstanceProperties`。継承と名前の隠蔽を整理した後、利用目的に合わせて対象を絞る。Queryの通常プロパティはpublic・書き込み可能が基本で、Builderの列取得がpublic getterを求めるのとは用途が違う。

<a id="model-section-7-1"></a>

#### 7.1 通常オブジェクト経路

```text
プロパティの候補
    → public / setter / アクセス可能 / Obsolete(error)でない
    → ColumnAttributeHelper.Read
    → Ignoreを反映
    → ClassifyColumnType
    → ResolveConverterBinding
    → CheckNonNullableDbNull
    → init / requiredの構築条件
    → ColumnInfo
```

[IsWritable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1250)はpublic setterを許し、internalまたはprotected internalはアセンブリ間アクセスを確認する。[IsObsoleteError](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1258)はObsoleteのError指定を見て、そのメンバーを生成コードから使わないようにする。

ローカル関数 [ResolveConverterBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1792)は [ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35)で変換器を選び、そのDB型も`ClassifyColumnType`へ渡して`ConverterReadBinding`へ縮約する。[CheckNonNullableDbNull](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1806)は非nullable参照型がDB NULLでnullになり得ることをInfo診断にする。

[BuildUnmappedRequiredColumn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2130)は、DBから読まないがC#の構築上は設定が必要なメンバーを、`Ignored`かつ`RequiresInitOnlySet`として残す。ModelはDBの列対応だけでなく、合法な`new T`を出すための計画でもある。

<a id="model-section-7-2"></a>

#### 7.2 record主コンストラクタ経路

[TryGetRecordPrimaryConstructor](../Smart.Data.Accessor.Generator/Helpers/AccessorSymbolExtensions.cs#L11)は、引数を持ち、宣言構文の参照先がRecordDeclarationSyntaxであるコンストラクタを探す。通常のコンストラクタ宣言を主コンストラクタと誤認しないための判定である。

引数順に対応プロパティを探し、属性を読み取る。対応プロパティがない／Ignoreであっても、構築に必要な引数としてModelに残す。宣言既定値があるかは`HasDefaultValue`へ保存する。主コンストラクタ外のrequiredメンバーも構築の都合で別途残す。

<a id="model-section-7-3"></a>

#### 7.3 ClassifyColumnTypeが返す三つ組

[ClassifyColumnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2140)の戻り値は`(TypedReader, EnumCastFullName, EnumUnderlyingCast)`。単なるCLR型名の分類ではなく、**一列を読むC#式を組み立てる部品**である。

```text
long                  → (GetInt64, null, null)
int?                  → (GetInt32, null, null)  nullable性はColumnInfo.TypeFullNameに残る
DataType : int        → (GetInt32, DataType, null)
UnsignedKind : uint   → (GetInt32, UnsignedKind, uint)
専用getterのない型    → (null, null, null)
```

最後のケースは出力時に`ExecuteHelper.GetValue<T>`へ進む。enumでは中間キャストが必要な型があり、`(UnsignedKind)(uint)reader.GetInt32(...)`という順序を情報として残す。

<a id="model-section-8"></a>

### 8. 変換器の探索と検証

[ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174) → [Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206)。値を渡す側は`Resolve`の中から、列と戻り値を読む側は [ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35)から呼ばれる。

メンバーにTypeHandlerがある場合はその指定が優先される。複数なら問題として記録して最初を採る。未解決・無効な明示指定を、外側の別変換器へ黙って置き換える探索ではない。

明示指定がない場合は、method → accessor class → profileをたどり、そのスコープにある変換器のTClrが対象型に合うものを選ぶ。Nullable<T>はTへ戻して比較する。

`Validate`の三段階は、IValueConverter<TDb,TClr>を実装するか、TClrが一致するか、FromDb/ToDbを直接呼べるpublic staticメソッドとして持つか、である。TClrの不一致を問題にするのは明示指定だけである。最終的には`ConverterResolution`を返す。この一時値は型シンボルを持つが、呼び出し側が完全修飾名へ変換してから、増分キャッシュのModelへ入れる。

`ValueBindingResolver`は診断を作らず、見つけた問題を`ValueBindingProblem`のリストに積む。コアでは [ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)が、Builderでは`MethodResolver.ToDiagnostic`が診断へ変える。

| 問題 | コアの診断 | Builderの診断 |
| --- | --- | --- |
| UndefinedDbType（未定義のDbType値） | SDA0006 | SDA1004 |
| DbTypeConflict（`[DbType]`と`[DbType<TEnum>]`の併用） | SDA0203 | SDA1009 |
| ProviderDbTypeNotSupported（対応表にないTEnum） | SDA0209 | SDA1010 |
| ConverterNotIValueConverter | SDA0304 | SDA1011 |
| ConverterClrTypeMismatch | SDA0305 | SDA1012 |
| ConverterMethodsMissing | SDA0306 | SDA1013 |
| ConverterDuplicated | SDA0309 | SDA1014 |

Builderの列は、DbTypeの問題（SDA1004、SDA1009、SDA1010）をどのメソッドでも報告し、変換器の問題（SDA1011〜SDA1014）はエンティティを引数に取って値を束縛するメソッドでだけ報告する。読む側の変換器の誤りはコアがSDA0304などで報告するので、Selectのメソッドで同じ問題を二重に報告しない。Builderの値引数の問題は捨て、同じ引数を解析するコアが報告する（[詳細編5 §4](#builders-section-4)）。

共有部品`ConverterScopeHelper`の具体的な役割は [参照表](#reference) に示す。

<a id="model-section-9"></a>

### 9. POCOパラメータと書き戻し情報

[IsPocoParameter](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2208)はユーザー定義class/structのうちpublic getterを持つものを候補にする。BCL型、enum、配列、接続系、System名前空間の型などを除外する。これは一般的なシリアライザーではなく、Procedure/DirectSqlの引数を展開するための限定的な判定である。

[BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)は各プロパティを`PocoBindProperty`へ変える。

```text
args.Total
    PropertyName = Total             C#側のアクセス名
    ParamName = total_count          Name属性または命名規則で決まるDB名
    Direction = Output
    Binding.DbTypeExpression = DbType.Int32
    HandleName = __op_args_Total     実行後も値を取り出せるDbParameter変数
```

getter、Ignore、Obsolete(error)を考慮し、プロパティの型・方向・DB名を記録する。DbType・サイズ・enum・プロバイダ専用型・変換器は、引数と同じ [ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17)で`Binding`にまとめ、問題は`ValueBindingDiagnostics.Report`で診断にする。Input以外のプロパティは、DbTypeの指定がなければ変換器のTDb、なければプロパティの型から推論する。

[PocoOutputBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2321)は非Inputプロパティだけを取り出し、`WritebackTarget = args.Total`、プロパティの型、`Binding.Converter`を持つ`OutputBinding`へ変える。`ParameterName`・SQL内の名前・書き戻し先が別であることが、この補助メソッドの存在理由である。

方向の検証では、通常引数のOutputはout/ref、InputOutputはrefを求める。非同期Procedureでout/refを使うことも診断する。POCOプロパティへ書き戻す経路と、言語上のout/ref引数の経路を混同しない。

<a id="model-section-10"></a>

### 10. インラインSQLをソース位置に結び付ける

[CreateSqlOffsetLocationFactory](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1929) → [TryBuildOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1957) → 必要なら [TryBuildRawOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2059)。

SQL解析器の位置は「デコード後SQL文字列の何文字目か」であり、C#ソース上の位置とは一致しない。

```text
C#ソースの文字列: "SELECT\n..."
ValueTextのSQL:    SELECT + 改行1文字 + ...
                           ↑ ソース側では2文字の表記

map[SQL内オフセット] = リテラル表記内のオフセット
Location = token.SpanStart + map[offset]
```

通常文字列のエスケープ、verbatimの二重引用符、raw文字列の引用符数と複数行インデントを考慮する。対応できない式や照合不一致なら変換関数を返さず、SQL解析側は属性引数全体へフォールバックする。これがインラインSQLをシンボル段階で解析する理由である。

実装は文字列形式ごとの位置変換であって、C#リテラルを独自に完全評価する処理ではない。値そのものはRoslynの`ValueText`を使い、元ソースへの対応だけを補っている。

<a id="model-section-11"></a>

### 11. メソッドとクラスを完成させる

[GetImplementationSignature](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1261)は元のMethodDeclarationSyntaxを取得し、共通ヘルパーで実装用シグネチャを保存する。出力段で型名・修飾・パラメータを一から再構成するより、宣言との整合を保ちやすい。

正常にMethodModelを作った宣言を`handled`へ記録する。最後に、データ属性があり、未実装のpartial定義で、handledに入っていないもののシグネチャをfallbackへ回す。Model構築中の早期continueが最終出力へどう伝わるかは、この二度目の走査で分かる。

クラス依存の確定では、[HasUserDeclaredFieldOrProperty](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1540)でInject名と既存メンバーの衝突を調べ、[IsLikelyResolvableInjectType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1556)で値型・未構築ジェネリック等を警告する。Provider名やprofileの属性も検証する。

`RequiresConnectionFactory`は、収集したメソッドに`ConnectionPattern.None`が一つでもあるかで決まる。InjectのC#中での参照有無は構文から記録し、SQL中での参照有無は後の`CompleteModel`に任せる。最後に、これらの決定事項を`AccessorModel`へまとめる。

この時点のファイルSQLメソッドはまだSQL本文を持たない。一方で、接続・戻り値・列の読み方はすでに確定している。次章では、このModelへSQL由来のコード片を追加する。

<a id="sql"></a>

## 詳細編3: SQLファイル、トークン、ノード、C#コード片

[全体目次へ](#contents)


この章では、SQLの文字列が`MethodModel.SqlEmitCode`などに変わるまでを追う。解析器の呼び出し関係だけでなく、トークンカーソルと出力バッファが何を表すかも確認する。

<a id="sql-section-1"></a>

### 1. 全体の呼び出し木

```text
CompleteModel                                      ファイルSQLの入口
    ├─ BuildSqlMap
    ├─ MakeSqlKey / ResolveSqlKey
    └─ BuildSqlEmitCode
         ├─ SqlTokenizer.Tokenize
         │    ├─ Peek2Chars → Peek1Chars
         │    ├─ AddToken
         │    └─ SqlTokenizer.Normalize
         ├─ SqlTokenNormalizer.Normalize
         ├─ NodeBuilder.Build
         │    ├─ ParseComment → SkipToken → NextToken
         │    ├─ AddBody / AddPragmaNode → Flush
         │    └─ TrimBodyEdges
         ├─ NodeBuilder.CheckBraceBalance → SkipLiteral
         ├─ BindImplicitProperties → TryReadImplicitName → SkipWhiteSpace
         ├─ NodeEmitter.Emit
         │    ├─ パラメータ属性を引くコールバック
         │    ├─ メンバーの束縛を引くコールバック → FindMemberBinding
         │    ├─ EmitParamLine（ローカル関数）
         │    ├─ CodeExpressionHelper.InParameter / ConvertedValue
         │    └─ InParameters
         └─ OutputBindings / Usings / PendingReferencesの収集

BuildAccessorModel                                 インラインSQLの入口
    └─ BuildSqlEmitCode（同じ解析器）

ResolveReferences                                  SQL解析後の別Select
    ├─ IsResolvable
    └─ CollectPragmaImports → EnumerateStaticMemberPaths
```

<a id="sql-section-2"></a>

### 2. CompleteModelとSQLキーの所有関係

**呼び出し元:** Initializeに登録したSelectのラムダ。**入力:** 宣言由来のResult、SQL名と本文の集合、キャンセル。**戻り値:** 更新後のResult。元のModelを書き換えず、`keptMethods`と`fallbacks`を作り、recordのwith式で差し替える。SQLの内容が決まるのはこの経路であり、DBへの問い合わせはない。

[CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143)は`Result<AccessorModel>`と`ImmutableArray<(Path, Text)>`を受け、SQLに関する情報を加えた新しいResultを返す。入力にModelがなければ、そのまま診断を引き継ぐ。

[BuildSqlMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L90)は本文の辞書と衝突キーの集合を別々に作る。最初の本文を保持しても、重複していた事実は消さない。キーの比較はOrdinalである。

[MakeSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L111)は`ClassName + "." + (SqlAlias ?? Name)`を返す。[ResolveSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L114)は完全一致を優先し、なければ末尾Asyncを省いたキーを探す。衝突しているキーも「存在する」と扱い、別名へ逃げず衝突を診断する。

`ownedKeys` / `ownedByOther`は、同期・非同期メソッドがSQLを共有する場合に必要になる。

```text
同じクラスにQueryとQueryAsyncがある
    Query.sqlはQueryの完全一致キー
    QueryAsyncからもfallbackで利用できる
    ただし「QueryAsync自身にSQLファイルが併存する」とは扱わない
```

`hasOwnSqlFile`は単なるファイル存在ではなく、この所有関係も反映した判定である。InlineSql、DirectSql、Builder、Procedureが、自分のSQLファイルと競合するかを検査するときに使う。

| CompleteModel内の分岐 | 行うこと | 正常時の次の状態 |
| --- | --- | --- |
| キー衝突 | 診断、fallbackへシグネチャを追加 | そのメソッドのSQL解析をしない |
| InlineSqlTextあり | 対応ファイルとの併存検査 | 前段で解析済みのModelを維持 |
| DirectSql | 対応ファイルとの併存検査 | 元のModelを維持 |
| Builder / Procedure | 対応ファイルとの併存検査 | 元のModelを維持 |
| 通常のTwoWaySql | ファイル必須、本文を解析 | SQL関連フィールドをwith式で更新 |

最後にInjectのSQL参照を確認する。C#側で参照済みなら検査不要。未参照なら、該当クラス名で始まるSQL本文とinline本文から、`StringHelper.ContainsWholeWordIdentifier`で名前を探す。これは意味解析ではなく、未使用の可能性を知らせるInfo診断のための文字列検査である。

<a id="sql-section-3"></a>

### 3. BuildSqlEmitCodeは解析全体の調停役

**呼び出し元:** CompleteModel、インラインSQLを扱うBuildAccessorModel。**入力:** SQL本文、引数Model、bindMarker、診断位置。**戻り値:** 動的コード・静的本文・静的パラメータコード・OUT情報・usingの五つ組。**追加の出力:** 引数で受けた診断・保留参照・暗黙の束縛（`ImplicitBinding`）のリストへの追記。戻り値だけで成功可否や診断の全体を判断しない。

[BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)の戻り値は、コード文字列・静的SQL文字列・静的パラメータコード・出力ハンドル・usingの組である。診断・保留参照・暗黙の束縛は引数のリストへ追加する。

この関数を次の境界で区切って読む。

1. 空白だけのSQLを診断する。
2. Tokenizer → Normalizer → NodeBuilderを実行する。
3. Tokenizer例外をSDA診断へ変える。
4. 未知pragmaとC#ブロックの括弧を検証する。
5. UsingNodeをファイルヘッダー用情報として収集する。
6. 既知の引数名集合を作り、[BindImplicitProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2622)で引数名を省いた`/*@ Name */`を補う。続けて属性参照・メンバー参照のコールバックを作り、NodeEmitterへ渡す。
7. 未知のroot名、引数のメンバー参照をPendingReferenceへ回す。
8. SQLから参照されない引数のInfo診断を作り、Emitterの結果をModel向けに変換する。

空SQL・閉じないコメント等・波括弧不均衡では空のコード片を返す経路がある。診断を出しただけで必ずModelを丸ごと捨てるわけではない。正常時の情報だけでなく、どの出力を空にして戻るかも確認する。

<a id="sql-section-4"></a>

### 4. SqlTokenizerの状態と読み進め方

入口: [SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20)。状態は`source`、`current`、`tokens`、`blank`の四つが中心である。

| 状態 | 意味 |
| --- | --- |
| `source` | 元SQL全文 |
| `current` | まだ処理していない文字の位置 |
| `tokens` | 確定したトークン |
| `blank` | 直前に空白や除去コメントがあったことを示す保留フラグ |

`blank`は、見つけた空白を即座にすべて出力しないための状態である。[AddToken](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L103)で次の実トークンを追加するときに、必要なら一つのBlankを先に追加する。`a/* comment */b`を`ab`に接着しないことと、過剰な空白を増やさないことを両立する。

<a id="sql-section-4-1"></a>

#### 4.1 Peek2CharsとPeek1Chars

[Peek2Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L114)はCRLF、`--`、`/*`など二文字で判定すべき先頭を扱い、それ以外を [Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192)へ渡す。名前にPeekとあるが、実際にはカーソルを進めてトークンを確定する。

| 見つけたもの | 処理 |
| --- | --- |
| 改行・空白 | blankを立てる |
| `--`コメント | 行末まで進め、blankを立てる |
| 通常の`/* ... */` | 本文を除去し、blankを立てる |
| `/*+ ... */` | Hintトークンとして本文を保持 |
| `/*!` / `/*@` / `/*#` / `/*%` | Commentトークンとして指示を保持 |
| `'...'` | `''`のエスケープを考慮し、一つのBlockに保持 |
| 括弧・カンマ | 専用トークンにする |
| その他 | [IsBlockChar](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L267)が許す範囲をBlockにする |

SQL方言ごとの完全なlexerではない。特別に読む引用符はここでは単一引用符であり、SQLの演算子・識別子・型の意味まで分析しない。

[SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs)はError種別とPositionを運ぶ。コメント／引用符が閉じないとき、呼び出し元が適切なSDA診断と位置に変換できる。既定・メッセージ・内部例外付きのコンストラクタも同じ例外型の補助入口である。

<a id="sql-section-4-2"></a>

#### 4.2 二つのNormalize

[SqlTokenizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L39)は`Tokenize`の最後で呼ばれる。さらに呼び出し元が [SqlTokenNormalizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L7)を適用する。両者とも、先頭末尾Blankの除去、開き括弧直後・閉じ括弧直前・連続Blankの整理を行う類似処理である。

それぞれのローカル関数`TryFindLastTokenTypeWithoutComment`は、コメント指示を飛ばして直前の実トークン種別を見る。「Normalize」という名前が二つ見えても、SQL文法を別々に構文解析しているのではない。現行の呼び出し列として両方存在する。

<a id="sql-section-5"></a>

### 5. NodeBuilderはトークンを出力の意味へまとめる

[NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120)の状態は、`tokens`、トークン番号`current`、連結中の固定SQL`sql`、`bodyNodes`、`pragmaNodes`、`unknownPragmas`である。

固定SQLトークンはまず`sql`へ連結する。指示に達したら [Flush](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L99)でそこまでをSqlNodeとして確定し、指示ノードを追加する。

```text
Block("WHERE") + Blank + Block("Id") + Blank + Block(">=") + Blank
    → sql = "WHERE Id >= "
Comment("@ id")
    → Flush()でSqlNodeを確定
    → ダミーを消費
    → ParameterNode("id", false)
```

[AddBody](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L114)は本文ノードへ、[AddPragmaNode](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L108)はpragma側へ追加する。pragmaを本文より前にまとめて返すので、SQLのどこに`/*!using*/`があっても最終的にはファイルヘッダーへ集約できる。

<a id="sql-section-5-1"></a>

#### 5.1 ParseCommentの分岐

[ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192)はCommentの先頭記号を、出力上の意味へ変える。

| 記号 | 作るノード | 次のダミーを消費するか |
| --- | --- | --- |
| `!helper` | `UsingNode(true, type)` | しない |
| `!using` | `UsingNode(false, namespace)` | しない |
| その他の`!` | 未知pragma名の記録 | しない |
| `%` | `CodeNode` | しない |
| `#` | `RawSqlNode` | する |
| `@` | `ParameterNode` | する。括弧ならIsMultiple=true |

[SkipToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L241)は [NextToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L97)で空白を越え、次の値を読み飛ばす。開き括弧なら深さを数えて対応する閉じ括弧まで飛ばす。`Build`本体もループ末尾でcurrentを増やすため、戻った時点のcurrentが「消費したダミーの末尾」にあることを意識すると追いやすい。

`/*@ ids */(1, 2)`のダミー件数からパラメータ数を決めるわけではない。ここでは複数値という印だけを残し、本当の件数は実行時の`ids`から決まる。

[TrimBodyEdges](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L161)は先頭末尾のSqlNodeの空白を整理する。pragmaを取り除いた結果だけ空白が残る場合などを整えるもので、条件分岐の全組み合わせのSQL空白を正規化する処理ではない。

<a id="sql-section-5-2"></a>

#### 5.2 C#の括弧検査

[CheckBraceBalance](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L37)はCodeNodeだけを横断し、`{`で深さを増やし、`}`で減らす。負ならExtraClose、最後に正ならUnclosedBlock。[SkipLiteral](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L80)で通常の文字列・文字リテラルを飛ばし、`//`以降も括弧計数から除外する。

これは独立したC#パーサーではない。CodeNodeの型、式、ローカル変数、あらゆる文字列構文が有効かは、生成後のC#コンパイラによる検査も必要になる。

<a id="sql-section-6"></a>

### 6. NodeEmitter.Emitの三つの出力バッファ

本体: [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)。引数の少ない二つのオーバーロードは、既定の属性lookup・メンバーlookupと`@`を補って本体へ委譲する。

| ローカル変数 | 蓄積するもの | 最終的な使われ方 |
| --- | --- | --- |
| `sb` | StringBuilderを操作するC#コード | EmitResult.Code → MethodModel.SqlEmitCode |
| `staticSql` | 生成時に完成できるSQL本文 | StaticSqlText |
| `sbStaticParam` | パラメータ設定だけのC#コード | StaticParameterCode |
| `hasDynamicSql` | 固定SQLでは表せない要素があったか | 静的経路を採用するか |
| `counter` | ParameterNodeの出現番号 | @p0、@p1などの名前 |
| `outputBindings` | 出力パラメータのハンドル情報 | 実行後の書き戻し |

一つのパスで動的用コードと静的候補を両方作り、最後に`hasDynamicSql`で採用可能性を決める。静的SQLかどうかをDBや引数値に問い合わせない。

ローカル関数 [EmitParamLine](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L100)は同じパラメータ設定行を`sb`と`sbStaticParam`の両方へ追加する。静的経路を選んでも必要な設定が失われないための共有点である。

<a id="sql-section-6-1"></a>

#### 6.1 ノード別の出力

| 入力ノード | 動的用コード | 静的候補への影響 |
| --- | --- | --- |
| SqlNode | `__sb.Append("固定SQL");` | 本文へ同じ文字を加える |
| 単一Input ParameterNode | markerのAppendとAddInParameter | 本文へmarker、別バッファへ設定行 |
| 複数ParameterNode | `AddInParameters(__sb, __cmd, prefix, values, ...)`。要素のDbType・サイズ、または要素ごとに設定するラムダを添える | 動的に確定 |
| RawSqlNode | `__sb.Append(expression);` | 動的に確定 |
| CodeNode | C#断片をそのまま置く | 動的に確定 |
| UsingNode | メソッド本文には出さない | 別途ファイルヘッダーへ |

CodeNodeのifが囲む領域にSqlNodeとParameterNodeが並ぶことで、文字列の追加とパラメータの追加が同じ条件内に入る。Emitter自身がifの条件値を評価しているわけではない。

<a id="sql-section-6-2"></a>

#### 6.2 ParameterNodeの詳細

`StringHelper.ExtractRoot`で最初の`.`より前を取り出して既知引数か確認し、属性lookupへ渡す。番号はノードごとに進めるので、条件により実行されないノードがあっても、後続markerの名前は生成時に決まっている。

単一のInputの値は、引数の`Binding`を [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)へ渡して1行を作る。変換器用`AddInParameter<TConverter,TDb,TClr>`、enumの基底型キャスト、プロバイダ固有型の設定の選び方はPOCOやBuilderと共通である。`.`を含む名前はrootの`Binding`を使わない。rootの方向がInputならメンバーlookupを引き、`引数.プロパティ`の解決結果があればその`Binding`を使う。それ以外の`.`を含む式は束縛の情報なしで渡す。

複数値は [InParameters](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L207)で`AddInParameters`の呼び出しを作る。要素の`ElementBinding`がなければ、rootの`Binding`からDbTypeとサイズだけを使う。要素にenum・プロバイダ固有型・変換器があれば、要素ごとに`InParameter`と同じ設定をする`static (__c, __n, __v) => ...`のラムダを渡し、なければ要素のDbType・サイズを引数で渡す。

Output/InputOutput/ReturnValueでは、`AddOutParameter`等が返すDbParameterをハンドルへ代入する行を出す。DbTypeの指定がなければ`DbType.Object`を使う。InputOutputの初期値は [ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47)で変換器のToDbやenumのキャストを通す。ハンドルはSQL構築用tryの外で宣言され、実行後にも参照される。

Output/InputOutputでプロバイダ固有型があれば、ハンドルを対応する具象型へキャストして固有プロパティを設定する。通常のDbType引数と固有型の設定を同じものとして扱わない。

<a id="sql-section-6-3"></a>

#### 6.3 Returnする情報の意味

`hasDynamicSql == false`なら`StaticSqlText`を非nullにし、静的用の設定行を返す。trueならStaticSqlTextはnullで、SourceBuilderがStringBuilderPool経路を選ぶ。

`UndefinedParameters`はこの段階では確定したエラーではない。クラスメンバーやInject等の可能性があるため、呼び出し元がPendingReferenceとして後段へ運ぶ。`RequiresIEnumerable`もEmitterの結果にあるが、現在の`BuildSqlEmitCode`はその値をMethodModelへコピーしていない。戻り値の全フィールドが最終生成へ使われるとは限らない。

<a id="sql-section-7"></a>

### 7. BuildSqlEmitCodeから参照補完へ

既知の名前にはCancellationToken以外の引数名と、その`@`付き表記を入れる。属性lookupは [TrimVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2368)でC#の逐語識別子記号を外して辞書を引き、引数の`Binding`・`ElementBinding`・方向・出力ハンドル名を返す。メンバーlookupは [FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709)で`引数.プロパティ`の形だけを受け付けて`MemberBindings`を引き、そのプロパティの`Binding`を返す。`BuildMemberBindings`が作っておいた変換器や`[DbType]`の診断は、SQLから参照されたときにここで一度だけ報告する。

`BindImplicitProperties`は、[TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675) / [SkipWhiteSpace](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2700)で、既知の引数名でも予約語でも呼び出しでもない名前を読む。その名前を`ImplicitNames`に持つ引数を探し（`Name.Member`の形なら`ImplicitPathNames`を見て、型の静的メンバーと重なる組は除く）、候補が一つなら`/*@ 引数.Name */`へ書き換える。二つ以上ならノードを残し、未知rootの保留から外す。どちらの場合も`ImplicitBinding`として記録する。

未知rootの検査では [ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354) / [CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365)を使い、名前先頭の`@`を考慮しながら識別子を取り出す。引数を根にする`args.Member`は最初のメンバーをチェックし、呼び出し式または候補集合にない名前なら保留する。`dynamic`はこのメンバー検査を飛ばす。

未使用引数のInfo判定では、ParameterNodeとRawSqlNodeはrootを取り、CodeNodeは引数名の部分文字列が含まれるかを見る。完全な意味解析による参照数ではない。

[ResolveReferences](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1368)は、保留参照も暗黙の束縛もなければ入力Resultを返す。保留参照は [IsResolvable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1439)へ問い合わせる。

| 参照の種類・状態 | 判定 |
| --- | --- |
| rootがInject名、this、base、`ScriptHelper`のメンバー | 認める |
| rootが未確定の名前 | 元宣言の位置でLookupSymbols |
| 引数のMember | 保存した型名をSpeculativeTypeInfoで復元し、拡張メソッドも含むLookupSymbols |
| 元ツリーがない、型を確定できない | ここで誤診断せず、生成後の検査へ任せる |
| アクセサ内のいずれかのメソッドにSQL由来usingがある | 保留参照検査を通す |

暗黙の束縛は [CollectPragmaImports](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1467)で、SQLの`/*!using */`が取り込む静的メンバーと型の名前を集めて比べる。候補が一つで、同じ名前を`/*!using */`も取り込んでいればSDA0512とする。候補が二つ以上で、`/*!using */`も取り込んでいなければSDA0511とする。

解決したメソッドはPendingReferencesとImplicitBindingsを消し、未解決のものはSDA0507/0508/0511/0512とfallbackシグネチャへ変える。using/helperに存在しない名前を書いた場合や式全体が不正な場合まで、この名前検査だけで保証しているわけではない。

<a id="sql-section-8"></a>

### 8. 通し例のチェックポイント

`DynamicAccessor.QueryByOptionalId`を横に置くときは、次の値を順に追う。

```text
CompleteModel:
    sqlKey = DynamicAccessor.QueryByOptionalId

NodeBuilder:
    SqlNode / CodeNode(if) / SqlNode / ParameterNode(id) / SqlNode / CodeNode(})

NodeEmitter:
    counter: 0 → 1
    marker: @p0
    hasDynamicSql: CodeNodeによりtrue

完成MethodModel:
    StaticSqlText = null
    SqlEmitCode = AppendとifとAddInParameterのC#コード片
    OutputBindings = 空
    Usings = 空
    PendingReferences = 空
```

この出力を次章の`EmitMethod`へ渡すと、SQL構築コードの前後に接続・実行・読み取りの処理が付く。

<a id="emission"></a>

## 詳細編4: メソッド本体、行マッパー、列名照合の生成

[全体目次へ](#contents)


この章の対象は `AccessorSourceBuilder.cs`。ここにある`Build...Expression`はC#式の文字列を返し、`Emit...`は`SourceBuilder`へC#の行を書き込む。生成時の分岐と、出力するif/try/whileを区別して読む。

<a id="emission-section-1"></a>

### 1. Emitからの全体構造

[AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70)の入力はAccessorModelとOptionModel、出力は一つのpartial classのソース文字列である。

```text
Emit
    ├─ ヘッダー・using・namespace・partial class
    ├─ EmitConstructor
    ├─ BuildMethodMappings
    │    ├─ ShortTypeName
    │    ├─ ContainsMappedPropertyName
    │    └─ UniqueStructMemberName
    ├─ マッピング組ごと
    │    ├─ EmitOrdinalCacheStruct
    │    │    ├─ SelectSamplingTriple
    │    │    │    ├─ IsSamplingTripleSafe
    │    │    │    └─ CountSamplingCollisions → ComputeSamplingHash
    │    │    ├─ EmitDirectComparisonFromBody
    │    │    └─ EmitHashMatchMethod → ComputeSamplingHash
    │    └─ EmitRowMapperMethod → BuildColumnReadExpression
    ├─ メソッドごと EmitMethod
    │    ├─ シグネチャ・接続・コマンドの生成
    │    ├─ SQLソース別セットアップ
    │    └─ EmitInvocation
    └─ fallbackシグネチャにthrow本体を付ける
```

先頭ではAutoGenerated、nullable、既存実装のpragma、usingを出す。SQLの`Usings`は全メソッドから集めて重複除去し、通常using → static using、各名前順に並べる。この集約により、SQLのpragmaは生成ファイル全体の名前解決へ作用する。

<a id="emission-section-2"></a>

### 2. コンストラクタを決める

[EmitConstructor](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L258)はメソッドの接続方式をクラス依存へ集約した`RequiresConnectionFactory`を使う。

| Modelの状態 | 生成する依存 |
| --- | --- |
| Provider不要・Injectなし | 引数なしinternalコンストラクタ |
| Provider必要・ProviderNameなし | IDbProviderのフィールドと引数 |
| Provider必要・ProviderNameあり | IDbProviderSelectorのフィールドと引数 |
| Injectあり | 上記に続けて各サービスのフィールドと引数 |

Providerはnull合体throw、InjectはThrowIfNullの後にフィールドへ代入する。コンストラクタのパラメータ順は登録コードの`EnumerateDependencyTypes`と対応する。

<a id="emission-section-3"></a>

### 3. マッパー共有と名前の決定

[BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)は二つを返す。

- `MethodMappings`: メソッド番号から利用するMappingSetを引く配列。
- `MappingSets`: 実際に一度ずつ出力するMappingSetのリスト。

共有キーは`(ElementTypeFullName, UseRecordPrimaryConstructor, QueryColumns)`。返す型だけでなく、列名・getter・変換器・null処理・構築方法が同じかを見る。SQLや引数が違う検索メソッドでも、行変換が同じなら共有できる。

[ShortTypeName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L191)は型引数部分を深さで除去し、末尾の型名から有効な識別子の材料を作る。短名を元に`__DataEntityOrdinals`、`__MapDataEntity`などを作り、使用済みの生成名と衝突したら連番を付ける。

[ContainsMappedPropertyName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L234)は序数structのフィールド名との衝突、[UniqueStructMemberName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L246)は`__From`や`__Match`などの内部メソッド名との衝突を避ける。型の短名を別々に一意化するだけでは、struct名とmapper名の交差衝突を防げないので、生成識別子全体で使用済み名を管理する。

<a id="emission-section-4"></a>

### 4. EmitMethodを出力する順に読む

[EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)は、SQLと実行を合成する中心である。

**呼び出し元:** Emit。**入力:** SourceBuilder、MethodModel、クラスから取り出したproviderName、対応するMappingSet。**結果:** builderへのメソッド宣言と本体の追記。戻り値はない。SQLの再解析や型シンボルの検索をせず、Modelで確定した分岐をC#の制御フローへ変える。

| 出力順 | 読むModel | 生成する内容 |
| --- | --- | --- |
| 1. 宣言 | Signature / ReturnShape | partial実装のシグネチャ、必要ならasync |
| 2. キャンセル | Parameters.IsCancellationToken | tokenの式、なければdefault |
| 3. 接続 | ConnectionPattern / ProviderName | 引数接続、transaction接続、provider接続 |
| 4. コマンド | reader形か、timeout | CreateCommand、Transaction、CommandTimeout |
| 5. SQL | SqlSource / SQL関連フィールド | ソース別の本文とパラメータ設定 |
| 6. 実行 | MethodType / ReturnShape / MappingSet | Execute / Reader / 読み取りループ |
| 7. 所有権処理 | reader形、接続を所有するか | WrappedReaderへ渡す経路のcatch |

保存済みSignatureがあればそれを使い、async形では`partial`の前に`async`を差し込む。Signatureが空の場合はModelの型名と引数から組み立てる。テストで直接作ったModelも扱える構造である。

[IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L332) / [IsReaderShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L337)は、この制御フローを選ぶための集合判定。[AppendCodeLines](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L340)はSQL段階の改行区切りコード片を現在のSourceBuilderの字下げに合わせて挿入する。C#の構文木として再解析したり、CodeNodeのif内部を自動整形したりはしない。

<a id="emission-section-4-1"></a>

#### 4.1 接続取得と破棄の範囲

同期のQuery/Executeは`using var __cmd`を作る。接続を引数から受け取る場合は閉じていれば開くが、生成メソッドのusing対象は接続自体ではない。transactionならそのConnectionを使い、コマンドへTransactionを設定する。

provider方式は`__connection = ...CreateConnection()`を生成し、通常経路では接続もメソッドに所有させる。同期形では接続も`using var`で宣言する。非同期形ではOpenAsync等を使い、reader返却形でなければコマンドと接続を`var`で宣言した直後に、[EmitAwaitUsing](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L369)で`await using var __cmdDisposer = TaskAsyncEnumerableExtensions.ConfigureAwait(__cmd, false);`の形を出して非同期に破棄する。非同期のQueryが開く`__reader`も同じ形である。

reader返却形は、返した後もコマンドと接続が必要なので、usingで閉じずにWrappedReaderへ所有権を移す。`EmitMethod`のtry/catchはコマンド作成後、SQL設定からreader返却までを囲む。接続の取得やOpenそのものまで同じtryに含まれている、と広く読み替えない。

<a id="emission-section-5"></a>

### 5. SQLソース別のセットアップ

```text
EmitMethod
    DirectSql        → EmitDirectSqlSetup
    ProcedureName有  → EmitProcedureSetup
    Builder名有      → BuilderContextを作り、生成ヘルパー呼び出しを出力
    それ以外         → TwoWaySql
        StaticSqlText非null → literal + StaticParameterCode
        null                 → Rent / try / SqlEmitCode / finally Return
```

2way SQLの場合、OutputBindingsのDbParameterハンドルをtryより前に宣言する。SQLを作るスコープと実行後に値を読むスコープを分けても、ハンドルを参照できるためである。

静的SQL経路ではCommandText代入とパラメータ設定だけを出す。動的経路ではStringBuilderを借り、SQL本文確定直後のfinallyで返す。DBからの結果取得までStringBuilderを保持しない。

<a id="emission-section-5-1"></a>

#### 5.1 DirectSqlとProcedure

[EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)は指定されたSQL引数をCommandTextへ設定し、それ以外の値引数を処理する。構造引数とReturnValueの引数は除外し、POCOなら [EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)でプロパティごとに処理する。

[EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700)はCommandType.StoredProcedureと手続き名を設定し、同様にパラメータを追加する。`MapsProcedureReturnValue`なら別途`__returnValue`をDbType.Int32で追加する。

単純な引数のDB名は`BindMarker + parameter.Name`。POCOなら`BindMarker + property.ParamName`。2way SQLの出現番号`@p0`とは別の命名経路である。

どちらも値一つ分を [EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)で出す。Inputは`CodeExpressionHelper.InParameter`の1行、Output・InputOutput・ReturnValueは`AddOutParameter`等が返すDbParameterをハンドルへ代入する行である。DbTypeの指定がなければ`DbType.Object`を使う。ハンドルを持つ方向でプロバイダ専用型があれば、ハンドルを具象DbParameter型へキャストして専用プロパティを設定する。

<a id="emission-section-5-2"></a>

#### 5.2 値式を作る補助メソッド

| メソッド | 主な呼び出し元 | 作るもの |
| --- | --- | --- |
| [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | EmitDirectedParameterのInput、2way SQL、Builder | 変換器用overload、enumキャスト、プロバイダ専用型の設定、DbType・サイズを含む1行 |
| [CodeExpressionHelper.ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47) | InputOutput | ToDb（nullableガードつき）やenumキャストを通した値式 |
| [BuildOutputValueExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L52) | EmitOutputWriteback | GetOutputValue、変換器があればFromDbで包む式 |
| [BuildScalarReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L57) | ExecuteScalarの実行 | ConvertScalar、必要ならFromDbで包む式 |

Inputで変換器を使う場合は、元の値を`AddInParameter<TConverter,TDb,TClr>`へ渡し、共通ランタイムにnull処理とToDbを任せる。InputOutputでは通常のAddInOutParameterへ渡す値を作るため、ToDbを含む式を直接組み立てる。見た目が似た二種類の補助関数がある理由である。どちらも`ValueBindingInfo`を受け取るので、引数・POCOのプロパティ・2way SQLで同じ式になる。BuilderもInputの設定に`InParameter`を使う。

<a id="emission-section-6"></a>

### 6. EmitInvocationの分岐

[EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849)は、まずreader形を [EmitReaderInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L768)へ委譲し、その次にExecute/ExecuteScalar、それ以外にQueryの読み取りを出す。

<a id="emission-section-6-1"></a>

#### 6.1 Execute / ExecuteScalar

| 形 | 実行の生成 | 値を返す前の処理 |
| --- | --- | --- |
| Void / Task / ValueTask | ExecuteNonQuery、非同期ならAsyncとawait | OutputBindingsを書き戻す |
| ExecuteのScalar系 | ExecuteNonQueryの影響行数 | OUTがあれば一時変数へ保存してから書き戻す |
| ExecuteScalarのScalar系 | ExecuteScalar + BuildScalarReadExpression | OUTがあれば一時保存してから書き戻す |
| MapsProcedureReturnValue | ExecuteNonQueryの後にGetOutputValue | 通常OUTを書き戻してからRETURN値を返す |

`EmitOutputWriteback`はすべての実行形に無条件で付く後処理ではない。現行実装ではExecute/ExecuteScalar側の該当分岐から呼ばれ、Queryやreader返却の分岐には同じ呼び出しがない。OutputBindingsが存在することと、すべての戻り値形で同じ書き戻しが行われることを同一視しない。

<a id="emission-section-6-2"></a>

#### 6.2 Query

`mapping.OrdinalsName + "." + mapping.FromName`と`mapping.MapperName`を使い、宣言済みの序数structとマッパーを直接呼ぶ。

| ReturnShape | 生成される読み取り |
| --- | --- |
| List | List生成 → 最初のRead → 序数解決 → do/whileでAdd |
| TaskList | 同じ構造でExecuteReaderAsync / ReadAsync |
| IteratorEnumerable | 最初のRead → 序数解決 → do/whileでyield return |
| AsyncEnumerable | ExecuteReaderAsync / ReadAsyncとyield return |
| Scalar | 最初の行だけ変換。行がなければdefault |
| TaskScalar / ValueTaskScalar | 単一行の非同期形 |

[QueryReaderBehavior](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L844)は複数行でSingleResult、単一行でSingleResult | SingleRowを返す。SequentialAccessを付けないのは、生成マッパーがプロパティ順に読み、実際のordinal昇順を保証しないためである。

<a id="emission-section-6-3"></a>

#### 6.3 Reader返却とCommandBehavior

[EmitReaderInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L768)はコマンドとreader、所有する場合はconnectionをWrappedReaderへ渡す。引数接続なら、生成コードが開いたときだけCloseConnectionを加える。ユーザーのReaderBehaviorがあればORする。

[CommandBehaviorText](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L813)は既知のflagを名前付きC#式へ変え、未知の残りbitは数値キャストで保持する。これはDB動作を評価する関数ではなく、flag値のソース表現を作る関数である。

<a id="emission-section-7"></a>

### 7. OutputBindingを実際の代入にする

[EmitOutputWriteback](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L746)には二経路ある。

```text
WritebackTargetあり（POCO）
    args.Total = GetOutputValue<T>(handle)
    型はWritebackTypeFullName、変換器はOutputBinding.Converter

WritebackTargetなし（通常out/ref引数）
    ParameterNameで元のParameterModelを探す
    RefKindがNoneならスキップ
    引数 = GetOutputValue<引数型>(handle)
    変換器はParameterModel.Binding.Converter
```

どちらの経路も右辺は [BuildOutputValueExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L52)で作る。変換器がなければ`GetOutputValue<T>(handle)!`である。変換器があれば、`handle.Value`がnullかDBNullなら`default(T)`、それ以外はTDbとして読んで`FromDb`を呼ぶ。2way SQLのOUT引数は、WritebackTargetを持たないのでout/ref引数の経路で書き戻す。

<a id="emission-section-8"></a>

### 8. 一列の読み取り式とオブジェクト構築

[BuildColumnReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1050)が作るのは代入の右辺である。列が存在するかは呼び出し元が扱い、この関数はDB NULLと読み取り型を扱う。

| ColumnInfoの状態 | 右辺の生成形 |
| --- | --- |
| Converterあり | TDbのgetterまたはGetValue<TDb> → Converter.FromDb |
| TypedReaderMethodあり | GetInt32等。enumなら必要なキャストを付ける |
| 上記以外 | ExecuteHelper.GetValue<T> |

型別・converter経路は、SkipNullCheckでなければIsDBNullの三項式で囲む。`default(int?)`のように型を明示するのは、三項式の型推論でnullableのnullが0に化けることを避けるためである。GetValue<T>の経路は共通ヘルパー側のNULL処理を使う。

[EmitRowMapperMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1103)はその式を、生成計画の構築方式へ埋め込む。

| 構築方式 | 列があるとき | 列がない／無視するとき |
| --- | --- | --- |
| 通常setter | newの後で代入 | 代入せず初期値を保つ |
| init / required | newの初期化子内で代入 | 型付きdefaultを入れる経路 |
| record主コンストラクタ | 名前付き引数へ値式を入れる | 型付きdefault。Ignoredで宣言既定値がある引数は省略 |
| マッピング対象外のrequired | DB読み取りなし | 初期化子へdefaultを入れる |

`o.Property < 0`は欠落列、`reader.IsDBNull`は存在する列のNULLであり、異なる情報である。序数を使う場所は次節で生成する。

<a id="emission-section-9"></a>

### 9. EmitOrdinalCacheStructの二段階

[EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340)は生成時に列名をグループ化し、その結果を使う実行時コードを出す。

<a id="emission-section-9-1"></a>

#### 9.1 生成時に列名をまとめる

Ignored列を除き、ColumnNameをOrdinalIgnoreCaseでまとめる。同じ列名を参照する複数プロパティがあっても、名前の探索は一グループとして扱える。

```text
ColumnInfo:
    A → Name
    B → NAME
    C → Id

groupNames = [Name, Id]
groupIndexByColumn = [0, 0, 1]

実行時にNameが列3なら、序数structのAもBも3になる
```

structのフィールド名はプロパティ名、コンストラクタ引数名はp0/p1/...と固定する。フィールド名と引数名の隠蔽を考慮して代入にthisを付ける。`__From`等の生成メンバー名も衝突回避済みのものを使う。

<a id="emission-section-9-2"></a>

#### 9.2 少数列の直接比較

[EmitDirectComparisonFromBody](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1503)はグループごとのintローカルを-1で初期化し、GetName(i)を期待列名と比較するコードを出す。最初に一致したordinalを保持し、全グループ解決で打ち切る。1グループなら単純な一致とbreakだけになる。

列名グループ数が16以下なら原則この経路。生成時に比較対象を列挙できるので、実行時の辞書を作る必要がない。

<a id="emission-section-9-3"></a>

#### 9.3 多数列のサンプリングハッシュ

グループ数が閾値を超えると [SelectSamplingTriple](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1293)で、列名のどの三文字をハッシュに使うかを選ぶ。

```text
SelectSamplingTriple
    空の列名あり             → null（直接比較）
    既定の先頭・中央・末尾
        安全かつ衝突ゼロ     → 既定を採用
    その他の候補三つ組を探索
        安全なものの中で衝突数が最小の候補
        衝突ゼロなら早期終了
    安全な候補なし           → null（直接比較）
```

[IsSamplingTripleSafe](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1262)は、期待する全列名のサンプル位置がASCIIかを見る。生成器と対象アプリで異なるランタイム／Unicodeの処理を使っても、ハッシュ定数と実行時計算が食い違わないようにするためである。文字単位の大文字化だけでは、すべてのUnicodeのOrdinalIgnoreCaseと同じ判定にはならない。

[CountSamplingCollisions](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1279)は [ComputeSamplingHash](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1251)の重複を数える。ハッシュ式は概ね`長さ << 16 XOR 大文字化した3文字のシフト値`で、生成時と実行時に同じ式を使う。

[EmitHashMatchMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1442)は、ハッシュごとに列名候補をまとめたswitchを出す。同じハッシュを別々のcaseにするとC#として重複ラベルになるので、衝突を一つのcase内のEquals列にする。ハッシュの一致は候補の絞り込みに過ぎず、最後は必ずOrdinalIgnoreCaseで文字列を比較する。

`__From`の実行時本体ではstackallocしたordinal配列を-1で埋め、readerの列を走査し、`__Match`が返すグループ番号へ実際のordinalを保存する。解決済みのグループは上書きせず、全件解決で打ち切る。最後に`groupIndexByColumn`で各プロパティのフィールドへ展開する。

SkipLocalsInitは、出力オプションが有効かつこの作業バッファを使う経路にだけ付く。初期ゼロ化を省いても、この実装は自分でFill(-1)してから読む。

<a id="emission-section-10"></a>

### 10. ソースを横に置いた確認順

まず`EmitMethod`で通し例のConnectionArg → TwoWaySql動的経路 → Query/Listを追い、生成されたQueryByOptionalIdと照合する。次に`BuildMethodMappings`から同じDataEntityの3メソッドが共有するMappingSetを追う。その後、`EmitOrdinalCacheStruct`と`EmitRowMapperMethod`で、列名の一致と列値の読み取りが別のコードになることを確認する。

多数列の最適化は最後に読む。必要な不変条件は「生成時計算と実行時計算の一致」「最終判定は文字列比較」「最初の列を採用」「欠落は-1」の四つであり、ループやswitchはそれを満たすための実装である。

<a id="emission-runtime-boundary"></a>

<a id="emission-section-11"></a>

### 11. 生成コードが呼ぶランタイムへ情報を渡す

ここまでのEmitメソッドはGeneratorの実行である。ここからは、その出力をコンパイルしたアプリから呼ばれる部品を読む。列の対応表やSQLのノードをランタイムへ渡して解釈し直すのではなく、具体的な値とADO.NETオブジェクトを渡す。

```mermaid
flowchart LR
    N["NodeEmitter / SqlEmit：バインド行を出力"] --> B["生成メソッド：名前・引数値・DbCommand"]
    B --> P["ExecuteHelper：DbParameterを作る"]
    E["EmitMethod：SQL構築のtry/finallyを出力"] --> S["生成メソッド：Rent / Return"]
    S --> Pool["StringBuilderPool：バッファ再利用"]
    R["EmitReaderInvocation：ラッパー構築を出力"] --> W["WrappedReader：reader・command・所有接続"]
    W --> D["呼び出し側のDispose / DisposeAsync"]
```

<a id="emission-section-11-1"></a>

#### 11.1 ExecuteHelperへ渡す名前・値・型

横に開く: [ExecuteHelper](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L17)。

| 生成側で確定するもの | 実行時に渡すもの | ヘルパーの責務 |
| --- | --- | --- |
| `@p0`等の名前、overload、DbType/Size指定 | コマンドと実際の引数値 | DbParameterの生成・設定・追加 |
| INリストの名前prefix、要素のDbType/Sizeか要素ごとに設定するラムダ | IEnumerableの実体 | 件数に応じたmarker列とパラメータの追加 |
| Converterの型引数 | nullableを含む実際の値 | nullを考慮し、非null値にToDbを適用 |
| スカラー／OUTの取得型T | ExecuteScalarの結果／ハンドルのValue | DBNull処理と必要な値変換 |
| 専用getterがない列の取得型T | readerとordinal | GetValueからTへの読み取り |

[AddInParameter](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L42)の通常・generic版は、CreateParameter → 名前とInput方向 → AssignValue → cmd.Parameters.Add → ハンドル返却、の順である。AssignValueはnullをDBNullへ、enumを基底の数値へ変え、指定されたDbType/Sizeを付ける。

Converter版はTClrとNullable<TClr>のoverloadに分かれる。nullならToDbを呼ばず、値があればTConverter.ToDbへ渡し、その結果を通常のAddInParameterへ渡す。Generatorは変換器の選択を済ませ、ランタイムは一回の呼び出しにおける値の変換を行う。

[AddInParameters](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L96)はDbTypeとSizeを受け、もう一つの [AddInParameters](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L99)は要素ごとの設定を`Action<DbCommand, string, T>`で受ける。前者は`TypedBinder`、後者は`DelegateBinder`という構造体に包んで共通の`AppendInParameters`へ渡す。enum・プロバイダ専用型・変換器を持つ要素は、Generatorが後者のラムダで`AddInParameter`の1行を渡す。

値は、IReadOnlyListなら添字、それ以外なら列挙で取り出す。[AppendInParameter](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L148)が`prefix_index`の名前を作り、開き括弧またはカンマ、DbParameter、markerを同じ順序で追加する。null／空なら`(NULL)`だけを出す。

```text
生成時: ParameterNode(ids, IsMultiple=true)
    → AddInParameters(__sb, __cmd, "@p0", ids)という1行

実行時: ids=[10, 20]
    → SQLへ "(@p0_0,@p0_1)"
    → Parametersへ (@p0_0,10) / (@p0_1,20)
```

[ConvertScalar](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L24)と[GetOutputValue](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L235)は、null/DBNull → default、すでにT → その値、その他 → ConvertTo、という三段階。[GetValue](../Smart.Data.Accessor/Helpers/ExecuteHelper.cs#L283)はreader.IsDBNullを先に調べて同様の経路へ入る。ConvertToはNullableの基底型を含むTypeCache<T>を使い、enumならEnum.ToObject、それ以外ならInvariantCultureのConvert.ChangeTypeを使う。

この共通変換があるため、Generator内のBuildScalarReadExpressionやBuildColumnReadExpressionは、必要な型引数と呼び出し先の選択に集中できる。通常のQueryのGetInt64等は生成コードからreaderへ直接呼ばれ、このヘルパーを必ず通るわけではない。

<a id="emission-section-11-2"></a>

#### 11.2 StringBuilderPoolの状態と寿命

横に開く: [Rent / Return](../Smart.Data.Accessor/Helpers/StringBuilderPool.cs#L15)。

`cached`はThreadStaticの一枠。Rentは保存済みのbuilderを取り出して枠をnullへ戻し、Clearして貸し出す。枠が空なら容量256文字で作る。貸出中に同じスレッドで再びRentしても同じインスタンスを共有しない。Returnは容量が8,192文字以下なら保存し、それを超える大きなバッファは保持しない。

生成側が保証すべき範囲は、RentしたbuilderをSQL構築のfinallyでReturnすることと、ToString後はコマンドが文字列を保持することである。DBの読み取り中までプールのbuilderを借り続ける必要はない。これはSQL解析結果のキャッシュではなく、実行時に使う可変バッファの再利用である。

<a id="emission-section-11-3"></a>

#### 11.3 WrappedReaderへの所有権移譲

横に開く: [WrappedReaderのコンストラクタと破棄](../Smart.Data.Accessor/Helpers/WrappedReader.cs#L16)。

| 保存する状態 | 渡す理由 |
| --- | --- |
| reader | 呼び出し側が読み取りを続ける |
| command | readerを返してもコマンドを破棄せず、後でまとめて解放する |
| ownedConnection | providerから生成した接続だけを一緒に破棄する |

GetterやRead等は内側のreaderへ委譲し、ラッパー固有の役割は資源の寿命を一つにすることにある。Disposeはreader → command → ownedConnection、DisposeAsyncも同じ順に非同期破棄する。

一方、[Close](../Smart.Data.Accessor/Helpers/WrappedReader.cs#L212)はreader.Closeへの委譲だけで、ラッパーが保持する全資源のDisposeを直接呼ぶ実装ではない。呼び出し側のusing／await usingと、生成側が付けるCommandBehavior.CloseConnectionを、それぞれの役割として読む。

<a id="emission-section-11-4"></a>

#### 11.4 生成側へ戻って確認すること

ここまでを読んだら、NodeEmitterのparameterNameがそのままParameterNameになること、動的SQLのfinallyがバッファの貸出範囲と一致すること、reader返却では通常のusing宣言を出さないことをEmitMethodへ戻って確認する。具体的な往復は[詳細編7](#walkthrough)で行う。

<a id="builders"></a>

## 詳細編5: 標準QueryBuilderと共有の解析・出力部品

[全体目次へ](#contents)


`Smart.Data.Accessor.Generator`には、コアのDataAccessorGeneratorに加えて、標準SQLを作るQueryBuilderGeneratorもある。前章までの「実行コードを作る」経路に、別の「SQL準備用ヘルパーを作る」経路をつなぐ仕組みを読む。

<a id="builders-section-1"></a>

### 1. 二つのGeneratorの結合契約

実例: [BuilderAccessor.cs](../Smart.Data.Accessor.Tests/Accessors/BuilderAccessor.cs)。

```csharp
[Update(typeof(DataEntity), Table = "Data")]
[Execute]
public partial int Update(DbConnection con, DataEntity entity);
```

DataAccessorGeneratorはExecuteを見てコマンド実行を、QueryBuilder派生属性を見てヘルパー呼び出しを生成する。

```csharp
// コア側の生成メソッド内の形。接続取得などは省略。
var __context = new BuilderContext(__cmd);
Update__QueryBuilder(ref __context, entity);
return __cmd.ExecuteNonQuery();
```

QueryBuilderGeneratorは同じ宣言を入力に、次のヘルパーを別の生成ファイルへ出す。

```csharp
// 標準Builder側の生成形。型の完全修飾などを整理。
private static void Update__QueryBuilder(ref BuilderContext __context, DataEntity entity)
{
    var __cmd = __context.Command;
    __cmd.CommandText = "UPDATE \"Data\" SET \"Name\" = @Name, \"Type\" = @Type, \"Kind\" = @Kind WHERE \"Id\" = @k_Id";
    ExecuteHelper.AddInParameter(__cmd, "@Name", entity.Name);
    ExecuteHelper.AddInParameter(__cmd, "@Type", entity.Type);
    ExecuteHelper.AddInParameter(__cmd, "@Kind", (object?)(int)entity.Kind);
    ExecuteHelper.AddInParameter(__cmd, "@k_Id", entity.Id);
}
```

DataEntityのIdはKeyかつDatabaseManagedなのでSETには入らず、WHEREには入る。KindのenumキャストもBuilderが作る値式である。

二つのGeneratorは互いの生成済み構文を読み合わない。元の宣言から同じメソッド名と引数規則を得て、最終的に同じpartial classへコンパイルされることで接続する。

この接続点の実行時の型が[BuilderContext](../Smart.Data.Accessor/BuilderContext.cs#L5)である。コンストラクタはDbCommandを保持し、Commandプロパティがその同じ参照を返すreadonly ref struct。SQLの再解析やコマンドの複製はしない。コアが作ったコマンドへBuilderが本文とパラメータを設定し、そのままコアが実行することが、両Generatorの結合契約である。

<a id="builders-section-2"></a>

### 2. Builder全体の呼び出し関係

```text
QueryBuilderGenerator.Initialize
    ├─ transform: StandardModelBuilder.Build
    │    ├─ ClassScanner.ResolveClass
    │    ├─ ClassScanner.EnumerateMethods
    │    ├─ MethodResolver.Resolve
    │    │    ├─ EntityTableName
    │    │    ├─ ReadEntityColumns → ResolveColumn
    │    │    │    └─ ValueBindingResolver.Resolve / IsConverterProblem / ToDiagnostic
    │    │    └─ ResolveValueParams → ColumnName / HasAttribute / FindColumn / IsSameValueType
    │    │         └─ ValueBindingResolver.HasValueAttributes / ValueBindingResolver.Resolve
    │    └─ Targetsのデリゲート
    │         BuildInsert / BuildUpdate / BuildDelete / BuildCount /
    │         BuildTruncate / BuildSelect / BuildSelectSingle
    ├─ 診断出力
    └─ ソース出力: SourceOutput.Emit
         └─ コールバック: StandardSourceBuilder.EmitMethod
              ├─ SqlEmit.OpenMethod
              ├─ 操作ごとのEmit
              └─ SqlEmit.CloseMethod
```

`Targets`に入っているBuildメソッドはデリゲート経由で呼ばれる。直接呼び出しだけの機械的な一覧では関係が抜けるため、ここは対応表と一緒に読む。

<a id="builders-section-3"></a>

### 3. Initializeとクラス走査

[QueryBuilderGenerator.Initialize](../Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs#L15)はDataAccessor属性を入口にし、[StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29)へ変換を委譲する。SQLのAdditionalFilesとの結合はない。解析の観測名は`BuilderClassModel`。

[ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22)はnamespace、class名、partialか、profile、TypeMap、assembly/classのBindPrefixとNamingを`ClassScan`へまとめる。このClassScanはシンボルを持つ一時情報であり、そのまま出力段のキャッシュModelにはしない。

[ClassScanner.EnumerateMethods](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L47)は、各メソッドの属性をTargetsの型名と突き合わせる。

- 一致なしなら対象外。
- 包含classがpartialでなければSDA1001。
- 一つのメソッドに対象属性が複数ならSDA1002。
- 有効ならメソッドごとのBindPrefix/Namingを確定し、`MatchedMethod`と操作別デリゲートを返す。

[ClassScanner.ResolveBindMarker](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L112)はコア側と同じ意味の属性読み取りだが、共有Builderの独立した補助メソッドである。

<a id="builders-section-4"></a>

### 4. MethodResolverで操作共通の情報を作る

[MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17)は、属性とメソッドから`MethodResolution`を作る。

| 決める情報 | 優先・判定規則 | 次の利用先 |
| --- | --- | --- |
| テーブル名 | Table指定 → エンティティのName → 命名規則適用後の型名 | 各操作のSQL |
| 値引数 | connection / transaction / CancellationTokenを除く | ヘルパーのシグネチャ |
| エンティティ引数 | ページング属性がなく、指定型と一致する最初の値引数 | entity.Propertyの値式 |
| 列一覧 | エンティティのpublic getter、Ignoreを除外 | INSERT列、UPDATEのSET/WHERE、SELECT列 |
| 値引数と列の組 | Targetsの各行の`ParameterPairing`。`KeysInOrder`はキー列を順に、その後ろと`ByName`は列名で探す | 値引数の列名と`Binding` |
| バインドの型情報 | コアと同じ`ValueBindingResolver.Resolve`で、DbType、プロバイダ専用型、変換器、TypeMap、enumを`ValueBindingInfo`にまとめる | `CodeExpressionHelper.InParameter`のコード |

[EntityTableName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L251)と [ColumnName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L244)は明示Nameを優先する小さな境界である。明示名をNamingで再変換しない。テーブル名を決められなければSDA1003とnullを返し、StandardModelBuilderはそのメソッドをスキップする。

<a id="builders-section-4-1"></a>

#### 4.1 値引数の解決

[ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83)は値引数ごとに型名、DB名として使う列名、`Binding`、Limit/Offsetフラグを作る。[HasAttribute](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L258)がページング属性の存在を確認する。

ページング属性のない引数は、Targetsの行が指定する`ParameterPairing`でエンティティの列と組にする。`KeysInOrder`（Delete・SelectSingle）はi番目の引数をi番目のキー列に当て、列名をキー列の名前にする。キーより後ろの引数と`ByName`（Insert）は、[FindColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L138)が列名を大小を区別せずに探す。この場合の列名は引数から決めたもののまま。SourceBuilderは組み直さず、この列名を使う。

組の列があり、引数に値の属性がなく（[ValueBindingResolver.HasValueAttributes](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L121)）、[IsSameValueType](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L150)で型が同じ（`Nullable`は見ない）ときは、列のプロパティの属性を引数の型で解決する。引数に`[DbType]`・`[DbType<TEnum>]`・`[AnsiString]`・`[SqlSize]`・`[TypeHandler]`が1つでもあれば、引数の属性だけを使う。

`Binding`はコアの引数と同じ`ValueBindingResolver.Resolve`で作るので、DbType・サイズ・enum・プロバイダ専用型・変換器・TypeMapの扱いはコアと同じになる。問題のリストには`[]`を渡して捨てる。同じ引数はコアも解析し、SDA0006などで報告するためである。列から引き継いだ変換器の誤りもここでは報告しない。列の誤りとして§4.2の規則で報告される。

<a id="builders-section-4-2"></a>

#### 4.2 エンティティ列の解決

[ReadEntityColumns](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L213)は列属性を読み、KeyOrderでキーの相対順序を整える。キー以外の位置を保ちながら、キーの置かれた位置へソート済みキーを戻す処理なので、常に全キーを列一覧の先頭へ集めるわけではない。

[ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153)はプロパティの型と属性を`ValueBindingResolver.Resolve`へ渡して`Binding`を作る。変換器が決まり、同じCLR型へのTypeMapも併存すれば、既定が使われないことをSDA1007で知らせる。

見つかった問題は [ToDiagnostic](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L199)でSDA1004、SDA1009〜SDA1014へ変える。DbTypeの問題（SDA1004、SDA1009、SDA1010）はどのメソッドでも報告する。変換器の問題（SDA1011〜SDA1014、[IsConverterProblem](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L196)）は、エンティティを引数に取って値を束縛するメソッドでだけ報告する。`Resolve`は`entityParam is not null`を`bindsValues`として渡す。読む側の変換器の誤りはコアがSDA0304などで報告するので、Selectのメソッドで同じ問題を二重に報告しない。

<a id="builders-section-5"></a>

### 5. StandardModelBuilderの操作別Build

`StandardModelBuilder.Build`は共通のMethodResolutionを、操作に必要な小さいModelへ変える。操作種別enumではなく、Modelの派生型で後段の出力を分ける。

| 属性とBuild | 作る型 | 追加の判断 |
| --- | --- | --- |
| Insert → [BuildInsert](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L57) | InsertModel | 列とエンティティ引数名を保持 |
| Update → [BuildUpdate](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L60) | UpdateModel | 型・エンティティ引数がなければSDA1005、キーなしはSDA1006 |
| Delete → [BuildDelete](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L75) | DeleteModel | エンティティ指定時のキーなしをSDA1008で警告 |
| Count → [BuildCount](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L84) | CountModel | 共通情報のみ |
| Truncate → [BuildTruncate](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L87) | TruncateModel | 共通情報のみ |
| Select → [BuildSelect](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L90) | SelectModel | エンティティなしをSDA1005 |
| SelectSingle → [BuildSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L99) | SelectSingleModel | エンティティなしをSDA1005、キーなしをSDA1008 |

これらのBuildは診断を追加してもModelを返す経路がある。そのためSourceBuilderにもエンティティなしの場合の出力分岐が残る。診断後の不完全なSQL形を見て、正常な利用形として意図されていると解釈しないこと。

基底のStandardMethodModelはMethodName、TableName、ValueParams、BindMarkerを持ち、派生型がColumnsやEntityParamName等を追加する。StandardClassModelはそれらのメソッドと診断を等価比較可能な形で集める。

<a id="builders-section-6"></a>

### 6. SourceOutputとStandardSourceBuilder

[SourceOutput.Emit](../Smart.Data.Accessor.Shared/Builders/SourceOutput.cs#L11)はメソッド0件なら出力しない。1件以上ならpartial classの外枠を作り、渡された`emitMethod`を各Modelに対して呼び、`.QueryBuilders{providerTag}.g.cs`をAddSourceする。標準GeneratorのproviderTagは空文字列である。

[StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14)はまずOpenMethod、その後Model型のswitch、最後にCloseMethodを呼ぶ。CountとTruncateは短い固定SQLをこのswitch内で直接出すため、`EmitCount`や`EmitTruncate`というメソッドは存在しない。

<a id="builders-section-6-1"></a>

#### 6.1 操作ごとのSQL

| メソッド | SQLを決める情報 | バインドする値 |
| --- | --- | --- |
| [EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46) | entityモードは非DatabaseManaged列、引数モードはBindParams | entity.Property、または引数 |
| [EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76) | SETは非Key・非DatabaseManaged、WHEREはKey | SETはProperty名、Keyは`k_`付きmarker |
| [EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125) | BindParamsがあればWHERE。列名は各引数の`ColumnName` | 値引数 |
| [EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152) | 明示列一覧と、あればLimit/Offset | ページング引数。offset→limitの順で追加 |
| [EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188) | 明示列一覧と、各引数の`ColumnName`によるWHERE | 値引数 |

Selectは通常の値引数から任意のWHERE条件を自動生成しない。SelectSingleの「単一」はコア側の戻り値形とも組み合わせて実現され、ここで必ずLIMIT 1を追加する処理ではない。Countも任意の値引数からWHEREを生成するものではない。Modelに値引数があるというだけで、すべての操作がそれを同じように使うと考えない。

[Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)はSQL識別子を二重引用符で囲み、内部の二重引用符を二重化する。[AppendPaging](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L223)は指定があるLIMIT/OFFSET句を追加する。SQL識別子の引用と、C#文字列リテラルのエスケープは別工程である。

<a id="builders-section-7"></a>

### 7. SqlEmitの共通出力プリミティブ

| メソッド | 入力 → 出力 | 呼び出される場面 |
| --- | --- | --- |
| [OpenMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L15) | メソッド名と値引数 → staticヘルパー宣言、context.Command取得 | 各Builderメソッドの先頭 |
| [CloseMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L30) | SourceBuilder → スコープを閉じる | 末尾 |
| [BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32) | ValueParams → Limit/Offsetを除いた列 | INSERT引数モード、DELETE、SelectSingle |
| [EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35) | SQL文字列 → C#のCommandText代入 | 全操作 |
| [EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38) | DB名・値式・ColumnBinding → `CodeExpressionHelper.InParameter`の1行 | entityのINSERT/UPDATE |
| [EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | ParameterBinding → `CodeExpressionHelper.InParameter`の1行 | 値引数のバインド |
| [MemberAccess](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L48) | 引数名とプロパティ名 → C#のメンバーアクセス式 | entityの値式 |

ColumnFlagsの`IsKey` / `IsDatabaseManaged`、ParameterFlagsの`IsLimit` / `IsOffset`はbitフラグを読む小さい拡張メソッドである。SQLに必要な役割を名前付きの判定へ変え、Emit側が属性シンボルを参照しなくて済むようにしている。

<a id="builders-section-8"></a>

### 8. コアとBuilderを横断して確認する点

Updateの実例なら、MethodResolutionでIdがKeyとDatabaseManagedになること、BuildUpdateがエンティティ実体とキーを要求すること、EmitUpdateがSET/WHEREを分けること、SqlEmitがその値をDbParameterへ対応付けること、コアのEmitMethodが同名ヘルパーを呼ぶこと、の順で確認する。

SqlServer/MySql/PostgresのGeneratorは別プロジェクトだが、共有ClassScanner/MethodResolver/SqlEmitを使う同じ接続構造を持つ。方言固有の細部は本書の中心から外し、[既存の拡張ガイド](generator-guide.ja.md)へつなぐ。

<a id="reference"></a>

## 詳細編6: データ構造、共有ヘルパー、診断、検証

[全体目次へ](#contents)


処理の途中で「このフィールドはどこで埋められ、どこで使うか」を確認するための参照章。Source Generator内のModelと、シンボルを持つ一時的な解析結果を区別する。

<a id="reference-contracts"></a>

### Modelの契約と戻り値の読み方

Modelは、次段がシンボルやSQLを再解釈せずに使える情報の契約である。同じnullや空値でも、フィールドや段階によって意味が違う。

| 状態 | 意味 | 呼び出し側の処理 |
| --- | --- | --- |
| ResultのValueがnull | クラスの生成計画を作れていない | CompleteModelは診断を維持し、SelectAccessorsは出力対象にしない |
| ValueとDiagnosticsが両方ある | 計画に加えて報告する情報がある | 診断出力とModelの採用を別々に処理する |
| MethodsにないがFallbackSignaturesにある | 解析できなかったpartial宣言を覚えている | Emitがthrow本体を出し、元の診断を読むための形を保つ |
| ファイルSQLの未補完MethodModel | 型・引数・接続は確定、SQLは未解析 | CompleteModelを通してからEmitへ渡す |
| 完成した2way SQLのStaticSqlTextが非null | 生成時にSQL本文を確定できた | literalとStaticParameterCodeを出す |
| 完成した2way SQLのStaticSqlTextがnull | 静的候補を採用しない | 動的経路でSqlEmitCodeを挿入する。診断付き失敗結果でもnullになり得る |
| BuildSqlEmitCodeのCodeが空で診断あり | 空SQLや字句解析失敗等 | 戻り値に成功フラグはない。呼び出し側はこの組も保持でき、Error診断がビルドを失敗させる |
| PendingReferencesとImplicitBindingsが空 | この段階で持ち越す名前検査がない | ResolveReferencesは追加の意味解析を省略できる |
| QueryColumnsがない／空 | 共有マッパーを作る列がない | BuildMethodMappingsの該当スロットはnullのまま |
| SelectSamplingTripleがnull | 安全なハッシュ用文字位置を選べない | 出力をやめず、列名の直接比較を選ぶ |

「空だから対象外」「診断があるから出力されない」という共通規則は置けない。たとえばSQLファイルが見つからない場合はCompleteModelがfallbackへ回すが、ファイルが見つかった後のBuildSqlEmitCodeの失敗は、空のコード片と診断として戻る。これらは別の出口である。

recordとEquatableArrayは、構築し直したModelでも内容で比較できるようにする。`ISymbol`や`SyntaxTree`を出力計画へ持ち越さず、型名・フラグ・列・LocationInfoへ変換する。一方、位置も値の一部なので、意味が似た編集なら常にModelが同値になるという保証ではない。

#### SourceGenerateHelperとの境界

参照ガイドのGeneratorと本GeneratorはいずれもSourceGenerateHelperを使う。ソース中に定義のない呼び出しは、次の役割に分けて読む。

| 部品 | このGeneratorで担う契約 |
| --- | --- |
| Result / Results / DiagnosticInfo / LocationInfo | 値、診断、復元可能なソース位置を運ぶ |
| EquatableArray | 配列要素を含めてModelの内容を比較する |
| ForAttributeWithMetadataNameSyntaxTrees / ReportDiagnostics | 診断情報と現在のSyntaxTreeを報告時に接続する |
| GetImplementationSignature | 元のpartial宣言に対応する実装シグネチャを作る |
| ToCSharpExpression | 属性の定数を出力可能なC#式へ変換する |
| CSharpIdentifier / HintNameBuilder | 識別子のエスケープと生成ファイル名の構築 |
| SourceBuilder | インデント、スコープ、using、C#テキストを組み立てる |

SQLの字句規則、引数の方向、マッピング方式の選択は、この依存パッケージの役割ではない。Appendの個々の呼び出しを追う前に、呼び出し側が「ifを出す」「代入を出す」「スコープを閉じる」のどれを行うかを確認する。

<a id="reference-section-1"></a>

### 1. AccessorModelとOptionModel

[AccessorModel.cs](../Smart.Data.Accessor.Generator/Models/AccessorModel.cs)はクラス単位の計画、[OptionModel.cs](../Smart.Data.Accessor.Generator/Models/OptionModel.cs)はプロジェクト設定である。

| フィールド | 作る段階 | 消費する段階・意味 |
| --- | --- | --- |
| Namespace / ClassName / Accessibility | BuildAccessorModel | partial class、hint名 |
| ProviderName | class属性 | providerSelectorの名前付き取得、依存型選択 |
| RequiresConnectionFactory | メソッドのConnectionPatternの集約 | コンストラクタと登録ファクトリ |
| Injects | class属性とC#参照検査 | フィールド、依存引数、未使用診断 |
| Methods | 宣言解析、その後SQL解析・参照解決で更新 | マッパーとメソッドの出力 |
| Location | class構文の位置 | クラス診断、hint名衝突 |
| ServiceTypeFullName | 最初の直接実装interface | レジストリのサービス型 |
| FallbackSignatures | 解析対象だが正常Model化できない宣言 | throwを持つ最小partial実装 |
| OptionModel.SqlFolder | MSBuild設定、既定Sql | AdditionalFilesの絞り込み |
| OptionModel.SkipLocalsInit | 設定とunsafe可否 | 序数解決コードの属性 |

[InjectModel.cs](../Smart.Data.Accessor.Generator/Models/InjectModel.cs)はTypeFullName、Name、ReferencedInCode。ReferencedInCodeだけではSQL中の参照が分からないため、CompleteModelが追加の確認を行う。

<a id="reference-section-2"></a>

### 2. MethodModelのフィールド群

定義: [MethodModel.cs](../Smart.Data.Accessor.Generator/Models/MethodModel.cs)。列挙型も同じファイルにある。

| フィールド群 | 生産者 | 消費者 |
| --- | --- | --- |
| Name / Accessibility / Signature | 宣言シンボル・構文 | EmitMethod、ファイル解決、診断 |
| ReturnTypeFullName / ReturnShape / ScalarTypeFullName / ElementTypeFullName | ClassifyReturn | シグネチャ、実行API、返却、マッパー型 |
| MethodType | 実行種別属性 | EmitInvocation |
| SqlSource | SQLソース属性の排他検査 | CompleteModel、EmitMethod |
| Parameters | 引数解析 | シグネチャ、接続、バインド、キャンセル |
| ConnectionPattern / ConnectionParameterName / TransactionParameterName | 引数分類 | EmitMethodの接続・Transaction設定 |
| BindMarker | method → class → assembly | marker名、Builderとの契約 |
| BuilderMethodName | QueryBuilder派生属性 | `{Method}__QueryBuilder`呼び出し |
| ProcedureName | Procedure属性 | CommandTypeとCommandText |
| DirectSqlParameterName | 検証済みのSQL引数 | CommandTextの値式、バインドからの除外 |
| SqlAlias | MethodName属性 | SQLファイルのキー |
| SqlEmitCode | NodeEmitter.Code | 動的SQLのtry内に挿入するC# |
| StaticSqlText / StaticParameterCode | NodeEmitterの静的候補 | StringBuilderを使わない経路 |
| QueryColumns / UseRecordPrimaryConstructor | BuildColumnInfos | 共有MappingSet、序数、行マッパー |
| OutputBindings | SQL出力または宣言・POCO解析 | ハンドル変数の宣言と書き戻し |
| CommandTimeoutSeconds | CommandTimeout / Timeout属性 | cmd.CommandTimeout代入 |
| Usings | SQLのUsingNode | 生成ファイルのusing、参照補完の扱い |
| ScalarConverterTypeFullName / ScalarConverterDbTypeFullName | returnスコープの変換器 | ExecuteScalarの読み取り式 |
| MapsProcedureReturnValue | Procedureとscalar形 | ReturnValueパラメータの追加と返却 |
| Location | メソッド位置 | ファイルSQL等の診断、参照の検索位置 |
| InlineSqlText / InlineSqlLocation | Sql属性の値と構文位置 | inline解析、ファイル併存検査、診断位置 |
| ReaderBehavior | ReaderBehavior属性 | raw readerのCommandBehavior |
| PendingReferences | SQL参照のうち保留したもの | ResolveReferencesで確認後に除去 |
| ImplicitBindings | 引数名を省いた`/*@ Name */`を補った記録 | ResolveReferencesでSDA0511/SDA0512を確認後に除去 |

MethodTypeは「どう実行するか」、SqlSourceは「どうコマンドを準備するか」、ReturnShapeは「どう待ち・どう返すか」。同じenumへまとめると組み合わせごとに分岐が増えるため、出力の責務に合わせて軸を分けている。

<a id="reference-section-3"></a>

### 3. ParameterModel、POCO、出力ハンドル

[ParameterModel.cs](../Smart.Data.Accessor.Generator/Models/ParameterModel.cs)は、元のメソッド引数一つに対応する。

| フィールド | 伝える意味 |
| --- | --- |
| Name / TypeFullName | C#宣言と引数参照 |
| IsCancellationToken / IsDbConnection / IsDbTransaction | SQL値ではない実行上の役割 |
| Direction / RefKind | DBパラメータ方向とC#引数の方向を別々に保持 |
| Binding | 値を渡すときのDbType式・サイズ・enum基底型・Nullableか・プロバイダ専用型・変換器 |
| ElementBinding | コレクション型の引数で、INリストの要素に使う同じ形の情報。Output・InputOutputでは作らない |
| PocoProperties | 元の引数は一つでもDBパラメータが複数になる場合の展開結果 |
| MemberNames | SQLの`arg.Member`参照を一次検査するための名前集合 |
| ImplicitNames / ImplicitPathNames / ImplicitStaticMembers | 引数名を省いた`/*@ Name */`を補うための名前の候補 |
| MemberBindings | 2way SQLの`/*@ arg.Property */`に使うプロパティごとの束縛と、参照されたときに出す診断（[MemberBinding.cs](../Smart.Data.Accessor.Generator/Models/MemberBinding.cs)） |

`Binding`と`ElementBinding`の型は [ValueBindingInfo.cs](../Smart.Data.Accessor.Shared/Helpers/ValueBindingInfo.cs)の`ValueBindingInfo`である。プロバイダ専用型は`ProviderDbTypeInfo`（具象パラメータ型、プロパティ名、値式の三点）、変換器は`ConverterInfo`（変換器、TDb、TClrの完全名）にまとめる。同じファイルに、解決中だけ使う`ValueBindingScope`、`ConverterResolution`、`ValueBindingProblem`もある。Builderの`ColumnBinding`・`ParameterBinding`も同じ`ValueBindingInfo`を持つ。

[PocoBindProperty.cs](../Smart.Data.Accessor.Generator/Models/PocoBindProperty.cs)はPropertyName、ParamName、TypeFullName、Direction、Binding、HandleNameを持つ。Nameが二つあるのは、C#の`args.Total`とDBの`@total_count`を別々に表すためである。

[OutputBinding.cs](../Smart.Data.Accessor.Generator/Models/OutputBinding.cs)のParameterNameとHandleNameだけなら通常out/ref経路。WritebackTargetとWritebackTypeFullNameがあればPOCOの代入先が直接指定され、Converterがあればその値をFromDbで変換する。通常out/ref経路の変換器は、元の`ParameterModel.Binding.Converter`から取る。

SQL層にも`NodeEmitter.OutputBinding`という短いrecordがある。こちらは名前とハンドルだけで、`BuildSqlEmitCode`がGenerator全体のOutputBindingへ変換する。異なる層で同名の型を使っているため、namespaceと包含型を確認する。

<a id="reference-section-4"></a>

### 4. ColumnInfoとConverterReadBinding

定義: [ColumnInfo.cs](../Smart.Data.Accessor.Generator/Models/ColumnInfo.cs)、[ConverterReadBinding.cs](../Smart.Data.Accessor.Generator/Models/ConverterReadBinding.cs)。

| フィールド | どの生成判断に使うか |
| --- | --- |
| PropertyName | 序数structのフィールド名、C#プロパティ・ctor引数 |
| ColumnName | 実行時のreader.GetNameとの照合 |
| TypeFullName | 読み取りのfallback型、型付きdefault |
| TypedReaderMethod | GetInt32等の直接API |
| EnumCastTypeFullName / EnumUnderlyingCastFullName | getterからenumへ戻すキャスト列 |
| SkipNullCheck | IsDBNullガードを省くか |
| Converter | TDbの読み取りとFromDb呼び出し |
| RequiresInitOnlySet | newの初期化子で値を設定する必要があるか |
| Ignored | DB列対応から外すが、構築情報として残すか |
| HasDefaultValue | recordの無視された引数を省略可能か |

ConverterReadBindingはConverterTypeFullName、DbTypeFullName、DbTypedReaderMethodの三つ。DB側の読み取り方法をここまで解決してあるので、SourceBuilderは変換器のインターフェースを再解析しない。

<a id="reference-section-5"></a>

### 5. 診断とusingと保留参照

- [UsingDirective.cs](../Smart.Data.Accessor.Generator/Models/UsingDirective.cs): IsStaticとName。ファイルヘッダー用の値。
- [PendingReference.cs](../Smart.Data.Accessor.Generator/Models/PendingReference.cs): Textは診断表示、LookupNameは検索する名前、ParameterNameがあれば引数のメンバー検索、TypeFullNameは型の復元、Locationは診断位置。
- [ImplicitBinding.cs](../Smart.Data.Accessor.Generator/Models/ImplicitBinding.cs): Nameは引数名を省いて書いた名前、Memberは`Name.Member`の形のときの後ろの名前、ParameterNamesは候補の引数名、Locationは診断位置。
- [RegistrationMethodModel.cs](../Smart.Data.Accessor.Generator/Models/RegistrationMethodModel.cs): 出力先、元シグネチャ、services式、全件／名前空間フィルター、位置、fallback状態。

`Result<T>`、`EquatableArray<T>`、`DiagnosticInfo`、`LocationInfo`はこのフォルダの独自実装ではなく、SourceGenerateHelperパッケージ由来。前二者は計算結果と等価性、後二者はRoslynの生オブジェクトを長く持たずに診断情報を運ぶために使う。

<a id="reference-section-6"></a>

### 6. Builder側のデータ階層

| 型の群 | 含む情報 | シンボルの扱い |
| --- | --- | --- |
| ClassScan / MatchedMethod | 対象クラス、メソッド、属性、既定設定 | 解析中に使うシンボルを持つ |
| MethodResolver.EntityColumn | プロパティと列・キー属性 | 解析中のIPropertySymbolを持つ |
| MethodResolution | テーブル、エンティティ有無、値引数、列束縛 | 操作別Modelへ渡す解析結果 |
| ColumnBinding | 列名、プロパティ名、`ValueBindingInfo`、flags | 出力に使う値情報 |
| ParameterBinding | 引数名・型、列名（キーと組ならキー列の名前）、`ValueBindingInfo`、flags | 出力に使う値情報 |
| StandardClassModel | クラス情報、操作別Model列、診断 | 増分出力へ渡すModel |
| StandardMethodModel派生 | 共通情報に操作固有の列・実体引数等を追加 | 実際のSQL出力を駆動する |

定義は [Generator/Builders/Models](../Smart.Data.Accessor.Generator/Builders/Models) と [Shared/Builders](../Smart.Data.Accessor.Shared/Builders)。`StandardMethodModel`、`StandardClassModel`、Insert/Update/Delete/Count/Truncate/Select/SelectSingleの各Modelがある。Modelの型自体が操作を表すため、StandardSourceBuilderは派生型のswitchで振り分ける。

<a id="reference-section-7"></a>

### 7. 共有の属性・命名ヘルパー

<a id="reference-section-7-1"></a>

#### 7.1 EntityPropertyHelperとColumnAttributeHelper

[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7)は派生型から基底型へたどって名前の隠蔽を判定し、返すときは基底側から並べる。staticとindexerは候補から外す。ここでは用途ごとのpublic getter/setter条件は全部決めず、コアとBuilderの呼び出し側が選別する。

[ColumnAttributeHelper.Read](../Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs#L14)はName、Keyと順序、DatabaseManaged、IgnoreをColumnAttributeInfoへまとめる。列名未指定ならNameConverterを呼ぶ。DBから値を読む側はKey情報を必要としない場合があり、同じ属性読み取り結果から別のModelへ射影する。

<a id="reference-section-7-2"></a>

#### 7.2 NamingAttributeHelperとNameConverter

| メソッド | 入力 → 出力 | 役割 |
| --- | --- | --- |
| [NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13) | あるスコープの属性列 → 命名規則またはnull | 未指定とNoneを区別する |
| [FindInvalid](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L27) | 属性列 → 無効属性と値 | コア側の診断材料 |
| [IsDefined](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L44) | int → bool | 対応enum範囲を確認 |
| [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | 名前と規則 → 変換名 | 方式選択 |
| [ConvertCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L25) | 名前と大小指定 → 変換名 | Invariantの文字変換 |
| [ConvertSnakeCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L40) | 名前と大小指定 → snake_case | 大小の境界を単語境界にする |

SnakeCaseは小文字／数字から大文字への境界、大文字列の末尾から小文字への境界で区切る。既存のアンダースコアを維持し、前の文字カテゴリをBoundaryに戻す。例として`UserId`は`user_id`、`URLValue`は`url_value`になる。命名変換は生成時だけの処理である。

<a id="reference-section-7-3"></a>

#### 7.3 MappingAttributeHelper

| メソッド | 呼び出し関係と意味 |
| --- | --- |
| [ResolveProfile](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L12) | ExecuteConfigからprofile型を得る |
| [BuildTypeMapLookup](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L26) → [CollectTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L39) | class→profileの順で型キーとDbType/Sizeを収集する |
| [FindUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L70) → [CollectUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L81) | 採用しなかった無効値を診断材料として拾う |
| [TryGetTypeMap](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L94) | Nullableを外した型名で既定値を引く。`ValueBindingResolver.Resolve`とBuilderのSDA1007の判定が使う |

ここで型名文字列を辞書キーにするのは、解決後の情報を使いやすくするため。優先順位は収集順と先勝ちで表現される。既定値を適用するのは`ValueBindingResolver.Resolve`で、DbType・プロバイダ専用型・変換器のどれもないときだけTypeMapのDbTypeを使い、`[SqlSize]`がなければTypeMapのSizeも使う。引数、POCOのプロパティ、`引数.プロパティ`、Builderの列と値引数のどれも、値を渡すときはこの経路を通る。

<a id="reference-section-7-4"></a>

#### 7.4 ConverterScopeHelper

| メソッド | 役割 |
| --- | --- |
| [TryGetHandlerConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L19) | 属性の基底型をたどり、generic/non-generic TypeHandlerから型を得る |
| [CollectHandlerConverters](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L40) | 未解決もnullとして保持し、指定順に列挙 |
| [FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53) | TClrが対象型に一致する最初の変換器を探す |
| [TryGetConverterTypes](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L68) | IValueConverter実装の型引数TDb/TClrを得る |
| [UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | Nullable<T>ならTを返す |
| [ClrMatchesValueType](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L91) | 型シンボルの等価性で比較 |
| [HasCallableConversionMethods](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L94) → [HasCallableStatic](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L97) | public staticの通常メソッドFromDb/ToDbの存在確認 |

スコープの順序は`ValueBindingResolver.ResolveConverter`に、診断の作成はコアの`ValueBindingDiagnostics`とBuilderの`MethodResolver.ToDiagnostic`にあり、このクラスは属性読み取り・型比較の共通部品に留めている。

<a id="reference-section-8"></a>

### 8. C#式を安全なソース表現へ変える

`CodeExpressionHelper`は生成時の文字列関数である。

| メソッド | 作る表現 |
| --- | --- |
| [AddInParameterConverter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L12) | `AddInParameter<Converter,TDb,TClr>`というメソッド名 |
| [EnumCastValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L15) | enum基底型へのキャスト、nullableならHasValueガード |
| [DbTypeSizeArgs](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L20) | DbType/Sizeの末尾引数。DbTypeなしならSizeだけを`size:`で渡す |
| [SizeArg](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L31) | `, size: N`という名前付き引数。Sizeなしなら空文字列 |
| [InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | `ValueBindingInfo`からInputの`AddInParameter`呼び出しを1行で作る |
| [ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47) | ToDb（nullableならHasValueガード）かenumキャストを通した値式 |
| [StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | 引用符付きのC#文字列リテラル |

StringLiteralはSQLのエスケープではない。SQLや列名をC#のソースへ埋め込めるように、バックスラッシュ、二重引用符、改行、タブ、制御文字、Unicodeの行終端文字などを表現し直す。実行時に得られる文字列値は保持する。

InParameterは、変換器があれば`AddInParameter<TConverter,TDb,TClr>`、なければ`AddInParameter`を選び、enumなら`EnumCastValue`で値を包む。プロバイダ専用型があればDbTypeを渡さず、`SizeArg`だけを付けて戻り値を具象型へキャストし、専用プロパティを設定する。なければ`DbTypeSizeArgs`でDbTypeとSizeを付ける。DbTypeなしでSizeだけを渡すときに名前付き引数を使うのは、`AddInParameter`のDbType引数を飛ばすためである。

<a id="reference-section-9"></a>

### 9. 文字列検査とenum検査

[StringHelper.ExtractRoot](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L9)は最初の`.`より前の文字列を取り出すだけで、C#構文解析ではない。[ContainsWholeWordIdentifier](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L16)は前後の文字を [IsIdentifierChar](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L37)で確認し、`log`が`dialog`に誤一致しないようにする。InjectのSQL参照検査などの補助に使う。

[EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)はenumの定数値を列挙し、完全一致なら有効、Flagsなら既知bitの組み合わせか確認する。enumとして解決できない値までここで新しい診断対象にはしない。[ToText](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L44) / [ToInt64](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L47)は診断表示やbit比較のための変換である。

<a id="reference-section-10"></a>

### 10. 小さい型と互換実装を位置付ける

- [Token.cs](../Smart.Data.Accessor.Generator/Sql/Token.cs)と[TokenType.cs](../Smart.Data.Accessor.Generator/Sql/TokenType.cs): tokenizerから渡す種別と値。Tokenコンストラクタはその格納だけを行う。
- [Sql/Nodes](../Smart.Data.Accessor.Generator/Sql/Nodes): NodeBaseを基底にSqlNode、CodeNode、ParameterNode、RawSqlNode、UsingNodeを分ける。各コンストラクタはそのノードの値を保持し、動作はNodeBuilder／NodeEmitterに集中する。
- [WellKnownTypeNames.cs](../Smart.Data.Accessor.Shared/WellKnownTypeNames.cs): Roslyn上の型名比較で繰り返す名前の定数。
- [NamingConvention.cs](../Smart.Data.Accessor.Shared/Helpers/NamingConvention.cs): Generator側の命名規則表現。
- [Assembly.cs](../Smart.Data.Accessor.Generator/Assembly.cs): CLS設定、record/initのためのIsExternalInit、Index/Rangeの互換実装。

Assembly.csのIndexは後ろからの位置を反転値で保持し、GetOffsetで長さに対する位置へ戻す。RangeはStart/EndのGetOffsetから開始位置と長さを返す。これらはGenerator内部の`[..]`等をnetstandard2.0で使うための補助であり、SQLやアプリ側のマッピング規則ではない。

[Generator.csproj](../Smart.Data.Accessor.Generator/Smart.Data.Accessor.Generator.csproj)はRoslynコンポーネントとしてnetstandard2.0を対象にし、Shared配下をCompile Linkで取り込む。Sharedは独立した実行時DLLではない。SourceGenerateHelperはNuGet依存で、GetDependencyTargetPathsがGeneratorを実行する際に必要な依存の解決に関わる。

<a id="reference-section-11"></a>

### 11. Diagnosticsを読む

[Diagnostics.cs](../Smart.Data.Accessor.Generator/Diagnostics.cs)と[BuilderDiagnostics.cs](../Smart.Data.Accessor.Shared/Builders/BuilderDiagnostics.cs)は診断Descriptorの定義で、解析処理を呼ぶクラスではない。各プロパティのID、messageFormat、severity、customTagsを、診断を追加する呼び出し元と対応付ける。

| 帯域 | 主な問題 | 生成への影響を見る場所 |
| --- | --- | --- |
| SDA00xx | クラス・設定・Inject | BuildClassResult / BuildAccessorModel / SelectOption |
| SDA01xx | メソッド構造とソース競合 | BuildAccessorModel |
| SDA02xx | パラメータの型・方向 | 引数解析と方向検査 / ValueBindingDiagnostics |
| SDA03xx | 戻り値・列・変換器 | ClassifyReturn周辺 / BuildColumnInfos / ValueBindingResolver・ValueBindingDiagnostics |
| SDA04xx | SQLファイルの解決 | CompleteModel |
| SDA05xx | SQL解析と参照 | BuildSqlEmitCode / ResolveReferences |
| SDA06xx | 登録メソッド | RegistrationModelBuilder / EmitRegistrationMethod |
| SDA1xxx | 標準・共有Builder | ClassScanner / MethodResolver / StandardModelBuilder |

詳細なID・メッセージは [Diagnostics.md](../Diagnostics.md)を使う。DescriptorのError/Warning/Infoと、呼び出し側がModelを維持するか・除外するか・fallbackにするかは別の軸である。診断の位置情報も、SQLファイル本文からのものとinlineリテラルからのものとで取得方法が違う。

<a id="reference-section-12"></a>

### 12. 理解を検証するための往復

| ソース側で追った処理 | 対応するテスト・観察点 |
| --- | --- |
| 入力から生成テキスト、コンパイル | [GeneratorTestHelper](../Smart.Data.Accessor.Generator.Tests/GeneratorTestHelper.cs)、[GeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/GeneratedCodeTests.cs) |
| SQLのコメントとダミー消費 | [SqlPipelineTests](../Smart.Data.Accessor.Generator.Tests/SqlPipelineTests.cs) |
| ファイル所有とAsync省略 | [SqlFileResolutionTests](../Smart.Data.Accessor.Generator.Tests/SqlFileResolutionTests.cs) |
| 出力だけの境界 | [AccessorSourceBuilderTests](../Smart.Data.Accessor.Generator.Tests/AccessorSourceBuilderTests.cs) |
| 方向・型・変換器の診断 | [DiagnosticTests](../Smart.Data.Accessor.Generator.Tests/DiagnosticTests.cs)、同Converter/R1/R4のファイル |
| POCO展開 | [ProcedurePocoGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/ProcedurePocoGeneratedCodeTests.cs) |
| 登録の宣言と出力 | [RegistrationGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/RegistrationGeneratedCodeTests.cs) |
| キャッシュ境界 | [PipelineCacheTests](../Smart.Data.Accessor.Generator.Tests/PipelineCacheTests.cs) |
| 名前・型変換 | [NamingGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/NamingGeneratedCodeTests.cs)、[UnsignedEnumGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/UnsignedEnumGeneratedCodeTests.cs) |
| 値の束縛 | [ValueBindingGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/ValueBindingGeneratedCodeTests.cs)、[TypeMapGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/TypeMapGeneratedCodeTests.cs)、[MemberBindingGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/MemberBindingGeneratedCodeTests.cs) |
| 標準Builder | [AnsiQueryBuilderTests](../Smart.Data.Accessor.Generator.Tests/AnsiQueryBuilderTests.cs)、[BuilderScopeGeneratedCodeTests](../Smart.Data.Accessor.Generator.Tests/BuilderScopeGeneratedCodeTests.cs) |
| 実際のDB呼び出し形 | [DynamicSqlTests](../Smart.Data.Accessor.Tests/DynamicSqlTests.cs)、[ColumnMappingTests](../Smart.Data.Accessor.Tests/ColumnMappingTests.cs)、[BuilderTests](../Smart.Data.Accessor.Tests/BuilderTests.cs) |

生成したコードの文字列検査、生成コードのコンパイル、Mock接続による実行検査は、それぞれ異なる境界を見る。前段の診断テストが成功してもSQL方言や実DBの型変換まで証明されるわけではない。

末尾のメソッド索引では、Generator本体とリンクされるSharedの明示メソッド・コンストラクタ・ローカル関数について、ソース位置、直接呼び出し元・呼び出し先、対応する解説章をまとめる。

<a id="walkthrough"></a>

## 詳細編7: 一つの入力をローカル変数から実行結果まで追う

[全体目次へ](#contents)


各メソッドの説明をつなぎ、一つの検索メソッドがどの情報へ変わるかを追う章である。ソースを並べるときは、表の変数名を探し、分岐条件と次段へ渡す値を確認する。表は主要フィールドだけの抜粋であり、デバッガの完全なダンプではない。

<a id="walkthrough-section-1"></a>

### 1. 入力と、最初に固定する前提

既存の[DynamicAccessor](../Smart.Data.Accessor.Tests/Accessors/DynamicAccessor.cs#L7)には3メソッドがある。このうち最初のメソッドを追う。

```csharp
[DataAccessor]
internal sealed partial class DynamicAccessor
{
    [Query]
    public partial IReadOnlyList<DataEntity> QueryByOptionalId(
        DbConnection con, int? id);
}
```

対応する[SQLファイル](../Smart.Data.Accessor.Tests/Sql/DynamicAccessor.QueryByOptionalId.sql)は次の内容である。

```sql
SELECT Id, Name, Type, Kind FROM Data
/*% if (id != null) { */
WHERE Id >= /*@ id */0
/*% } */
```

`DataEntity`はId:long、Name:string、Type:int、Kind:DataTypeを持ち、DataTypeの基底型はint。命名・型変換の明示指定、Inject、Provider指定はこの例にない。引数idの実際の値はまだ存在しない。生成器が読むのは`int?`という型と、SQL内にある`id != null`という式の文字列である。

<a id="walkthrough-section-2"></a>

### 2. Initializeがこの入力を運ぶ

横に開く: [Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26)。

| ローカル変数・段階 | この例から流れる情報 |
| --- | --- |
| optionProvider | SqlFolder=`Sql`。その他はプロジェクト設定に従う |
| sqlFilesへの射影 | Path=`DynamicAccessor.QueryByOptionalId`、Text=上記SQL |
| sqlFilesのCollect | 他の対象SQLとともに集合へ入る |
| classResults | DynamicAccessor全体をBuildClassResultで解析したResult一つ |
| completed | クラスのResultとSQL集合を結合し、CompleteModel、ResolveReferencesへ渡す |
| collected / accessors | 全アクセサから出力名の衝突等を確認し、クラスごとのModelへ戻す |

SQLファイル一つにつきクラスModel一つを作る方式ではない。クラスModelが複数のMethodModelを持ち、SQL集合から各メソッドに必要な本文を引く。この粒度が、後のマッパー共有やクラス単位のAddSourceへつながる。

<a id="walkthrough-section-3"></a>

### 3. BuildAccessorModelで、値を処理する方法を決める

横に開く: [BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)、[ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591)。

<a id="walkthrough-section-3-1"></a>

#### 3.1 属性と引数

| ソース上で確認する情報 | この例で決まる値 | 後段への意味 |
| --- | --- | --- |
| methodType / executionKindCount | Query / 1 | EmitInvocationで行を読む |
| builder / procedureName / isDirectSql / inlineSql | null / null / false / null | ファイルから2way SQLを取得する |
| 引数con | IsDbConnection=true、RefKind=None | 接続として使う |
| 引数id | TypeFullName=`int?`、Direction=Input、RefKind=None | SQLが参照したときに入力値としてバインドする |
| idのBinding | DbType・サイズ・enum・プロバイダ専用型・変換器はなく、IsNullable=true | 通常のAddInParameterを使う |
| methodMarker | 既定の`@` | DB側のmarker名の先頭 |

ParameterModelは二つ作るが、DbParameterを二つ作るという意味ではない。conは構造引数であり、SQLにはidだけがParameterNodeとして現れる。

<a id="walkthrough-section-3-2"></a>

#### 3.2 戻り値と列

`ClassifyReturn`へIReadOnlyList<DataEntity>を渡すと、ReturnShapeはList、elementNameとelementSymbolはDataEntityを表し、scalarNameはnullとなる。呼び出し側のBuildAccessorModelは、このout引数elementSymbolをローカル変数entitySymbolで受ける。次にBuildColumnInfosが公開setterを持つプロパティを読む。

| QueryColumnsの要素 | ColumnName | TypedReaderMethod | EnumCastTypeFullName |
| --- | --- | --- | --- |
| Id | Id | GetInt64 | null |
| Name | Name | GetString | null |
| Type | Type | GetInt32 | null |
| Kind | Kind | GetInt32 | DataTypeの完全修飾名 |

この例の全列でSkipNullCheck=false、Ignored=false、RequiresInitOnlySet=false。通常のclassなのでUseRecordPrimaryConstructor=false。IdのKey/DatabaseManagedは標準BuilderのSQL生成に効く属性だが、Queryの結果からIdを読み取らなくする属性ではない。

メソッドの計画は次の形になる。型名は短縮表記。

```text
MethodModel
    Name                    = QueryByOptionalId
    MethodType              = Query
    SqlSource               = TwoWaySql
    ReturnShape             = List
    ElementTypeFullName      = DataEntity
    ConnectionPattern       = ConnectionArg
    ConnectionParameterName = con
    Parameters              = [con, id]
    QueryColumns            = [Id, Name, Type, Kind]
    BindMarker              = '@'
    InlineSqlText           = null
```

3メソッドとも接続を引数で受けるため、クラスのRequiresConnectionFactory=false。Provider/Injectの依存フィールドは不要となる。まだSQLを読んでいない段階で、接続管理と戻り値の形はここまで決まる。

<a id="walkthrough-section-4"></a>

### 4. CompleteModelで本文とメソッドを結び付ける

横に開く: [CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143)。

```text
sqlMap
    DynamicAccessor.QueryByOptionalId → SQL本文
    DynamicAccessor.QueryByIds        → INリストのSQL本文
    DynamicAccessor.QueryOrderBy      → ORDER BYのSQL本文
    ...他のアクセサのSQLも含む

ownedKeys
    { DynamicAccessor.QueryByOptionalId,
      DynamicAccessor.QueryByIds,
      DynamicAccessor.QueryOrderBy }

今回のメソッド:
    sqlKey        = DynamicAccessor.QueryByOptionalId
    isFallbackKey = false
    ownedByOther  = false
    hasOwnSqlFile = true
```

ファイル名衝突はなく、inline/DirectSql/Builder/Procedureの分岐にも入らない。TryGetValueが本文を返し、空の`pendingReferences`・`implicitBindings`リストとともにBuildSqlEmitCodeへ渡す。

`ownedKeys`はSQL集合の全キーではなく、このクラスのメソッドが完全一致で所有するキーである。今回Async省略のフォールバックは使わないが、名前が似た別メソッドのファイルを扱う際にこの区別が効く。

<a id="walkthrough-section-5"></a>

### 5. SQLをノードとコード片へ変える

横に開く: [BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) → [NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120) → [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)。

<a id="walkthrough-section-5-1"></a>

#### 5.1 トークンからノードへ

SqlTokenizerが改行を空白へ整理し、コメントの記号を保持する。NodeBuilderでは固定SQLを`sql`へため、指示コメントでFlushする。ダミー値0をSkipTokenが消費し、値のバインド先だけが残る。

```text
nodes（この例の本文順）
    SqlNode("SELECT Id, Name, Type, Kind FROM Data ")
    CodeNode("if (id != null) {")
    SqlNode("WHERE Id >= ")
    ParameterNode(Name="id", IsMultiple=false)
    SqlNode(" ")
    CodeNode("}")
```

CheckBraceBalanceではCodeNodeの開きと閉じが釣り合う。UsingNodeと未知pragmaはない。

<a id="walkthrough-section-5-2"></a>

#### 5.2 名前と属性のlookup

BuildSqlEmitCodeの`known`には`con`、`id`、`@con`、`@id`が入り、`paramMap`にはcon/idのParameterModelが入る。CancellationTokenだけを除外するため、knownにconがあること自体は異常ではない。

idの属性lookupは、`paramMap`にidがあるので、空の`Binding`、Direction=Input、出力ハンドルなしの`ParameterAttributes`を返す。lookupがnullを返すのは`paramMap`にない名前だけである。名前の既知判定はknownで別に済ませている。

<a id="walkthrough-section-5-3"></a>

#### 5.3 NodeEmitterの状態遷移

| 処理するノード | 主なローカル変数の変化 | sbへ書くコードの概念形 |
| --- | --- | --- |
| 最初のSqlNode | staticSqlへ本文を追加 | `__sb.Append("SELECT ... FROM Data ");` |
| CodeNodeのif | hasDynamicSql=false→true | `if (id != null) {` |
| WHEREのSqlNode | staticSqlへ条件句を追加 | `__sb.Append("WHERE Id >= ");` |
| ParameterNode | counter=0→1、parameterName=`@p0` | markerのAppendとAddInParameter |
| 空白のSqlNode | staticSqlへ空白を追加 | `__sb.Append(" ");` |
| CodeNodeの閉じ | hasDynamicSqlはtrueのまま | `}` |

`EmitParamLine`はAddInParameterの行をsbとsbStaticParamの両方へ書く。しかし最後にhasDynamicSql=trueなので、戻すStaticSqlTextはnull、StaticParameterCodeは空文字列となる。staticSqlに途中まで文字が入っていても、条件を無視したSQLとして採用しない。

返すCodeのうちバインド部分は次の実出力の簡略表記になる。

```csharp
__sb.Append("WHERE Id >= ");
__sb.Append("@p0");
ExecuteHelper.AddInParameter(__cmd, "@p0", id);
```

番号0はSQL内の出現順から決まり、idがnullか、値がいくつかは関係しない。同じSQLコメントに二度idを書いた場合も、出現ごとにcounterが進む。

<a id="walkthrough-section-5-4"></a>

#### 5.4 完成したModelへ戻す

```text
BuildSqlEmitCodeからCompleteModelへ
    code             = Append / if / AddInParameterのC#文字列
    staticSql        = null
    staticParam      = ""
    outputBindings   = []
    methodUsings     = []
    pendingReferences= []
    implicitBindings = []

method with { ... } をkeptMethodsへ追加
    → completedModel.Methodsへ置換
    → ResolveReferencesは保留参照も暗黙の束縛もないのでそのまま返す
```

ここでのcodeはSQL文ではない。次のEmitMethodの中へ挿入され、アプリ実行時にSQLを組み立てるC#である。

<a id="walkthrough-section-6"></a>

### 6. 一つのマッパーと、三つのメソッド本体を出す

横に開く: [BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)、[EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)。

<a id="walkthrough-section-6-1"></a>

#### 6.1 マッピングの共有

```text
setByKey
    (DataEntity, false, 同じ4列) → MappingSet一つ

mappingSets.Count = 1
methodMappings
    [0] → 同じMappingSet
    [1] → 同じMappingSet
    [2] → 同じMappingSet

MappingSetの名前
    OrdinalsName = __DataEntityOrdinals
    MapperName   = __MapDataEntity
    FromName     = __From
```

QueryByIdsとQueryOrderByはSQL構築方法が異なるが、同じDataEntityへの読み取りである。共有の単位がSQL文字列でなく列の変換計画なので、三つのメソッドで同じマッパーを使える。

列名グループは4件で、序数解決は直接比較の経路になる。ハッシュのサンプル位置を探す必要はない。

<a id="walkthrough-section-6-2"></a>

#### 6.2 メソッドの外枠へコード片を挿入する

| Modelの値 | Emit側の分岐 | 生成されるコード |
| --- | --- | --- |
| ConnectionArg | provider生成なし | conのOpen確認、con.CreateCommand |
| List | readerを返さず内部で使う | using varのコマンドとreader |
| StaticSqlText=null | 動的SQL | Rent → tryでコード片 → finallyでReturn |
| Query＋List | 複数行の同期読み取り | ExecuteReader(SingleResult)、Read、List.Add |
| 共有MappingSet | 既存の名前を参照 | __DataEntityOrdinals.__Fromと__MapDataEntity |

メソッド全体の実出力は[概念編7.1](#step-7)に載せている。ここまでで、各行をどのModelの値から出したか逆に説明できる。最後にEmitAccessorがクラス全体をSourceTextへ変え、hint名を付けてAddSourceする。

<a id="walkthrough-section-7"></a>

### 7. 生成後の二つの呼び出しを比較する

ここからはアプリの実行時。生成コードは同じまま、呼び出し引数だけが変わる。SQLの末尾空白は見やすく省略する。

| 実行時入力 | ifの評価 | CommandText | Parameters |
| --- | --- | --- | --- |
| id=null | false | `SELECT Id, Name, Type, Kind FROM Data` | 0件 |
| id=10 | true | `SELECT Id, Name, Type, Kind FROM Data WHERE Id >= @p0` | 名前@p0、値10の1件 |

AddInParameterがDbParameterを作り、その値をCommandへ追加する。id=10の文字をSQL本文へ埋め込む処理ではない。StringBuilderはCommandTextへ文字列を取り出した後、DB実行前にプールへ返る。

<a id="walkthrough-section-7-1"></a>

#### 7.1 列順を変えて返した場合

説明用に、readerが`Name, Kind, Id, Type`の列順と、`Alice, 1, 10, 2`の一行を返すとする。

```text
最初のReadがtrue
    __FromでGetName(i)を読む
    __ord0(Id)=2、__ord1(Name)=0、__ord2(Type)=3、__ord3(Kind)=1
    __resolved=4になって探索終了

__MapDataEntity(reader, in __o)
    entity.Id   = GetInt64(2)            → 10
    entity.Name = GetString(0)           → Alice
    entity.Type = GetInt32(3)            → 2
    entity.Kind = (DataType)GetInt32(1)  → Small
```

二行目以降では同じ__oを使う。別のメソッド呼び出しでは新しいreaderから再び序数を解決する。共有されるのはマッピングのコードであり、以前の結果の列番号ではない。

Readが最初からfalseなら、__Fromもマッパーも呼ばず空Listを返す。列が欠落すればそのordinalは-1で代入を飛ばし、列が存在してDBNullなら生成されたIsDBNullの分岐へ入る。

<a id="walkthrough-section-8"></a>

### 8. 条件を一つ変えたとき、どこから変わるか

以下は比較のための変更案であり、リポジトリのサンプルを変更するものではない。

| 変更する入力 | 最初に変わる判断 | Model／生成コードの違い |
| --- | --- | --- |
| SQLからifのCodeNodeを除き、WHEREを常時書く | NodeEmitterで動的要素がなくなる | StaticSqlTextが非nullとなり、CommandTextのliteralとバインド行を直接出す |
| idの実行時の値だけを変える | 生成済みifの評価 | Modelも生成ファイルも変わらず、SQL条件とParametersだけ変わる |
| 引数をids:IEnumerable<long>、SQLを`IN /*@ ids */(0)`にする | NodeBuilderのダミー括弧判定 | IsMultiple=true、AddInParametersを生成。実行時に@p0_0等へ展開 |
| 戻り値をTask<IReadOnlyList<DataEntity>>にする | ClassifyReturn | TaskListとなり、Open/ExecuteReader/Readが非同期の形になる |
| conを除いてprovider接続にする | ConnectionPatternの分類 | RequiresConnectionFactory=true、依存コンストラクタ、生成メソッド内の接続生成と破棄 |
| 同じSQL本文をSql属性へ移し、ファイルを除く | 属性分類とinline解析 | BuildSqlEmitCodeの呼び出しが宣言段階へ移り、診断位置もC#リテラルへ対応付ける |
| 対応SQLファイルをなくす | CompleteModelのTryGetValue | SqlNotFound診断、メソッドはfallbackへ移る |
| DataEntity.NameにNotNullColumnを付ける | BuildColumnInfos | SkipNullCheck=trueとなり、NameのIsDBNull分岐を省く |

INリストのnull／空入力はランタイムのAddInParametersで`(NULL)`になる。Task形への変更でもSQLのノード構造は同じである。このように、変更した情報がどの軸へ作用するかを分けると、すべての処理を最初から読み直さずに差分を追える。

次に[出力処理のランタイム境界](#emission-runtime-boundary)で、AddInParameter、StringBuilderPool、WrappedReaderが生成側から何を受け取るかを確認する。

<a id="method-index"></a>

## 付録: メソッドと直接呼び出しの索引

[全体目次へ](#contents)


この索引は、Generator本体とリンクされるSharedソースの定義位置、直接の呼び出し元・先、解説章を対応付ける。呼び出し関係と行番号は、冒頭に記したソースで解析している。

### 索引の範囲と読み方

- 対象は明示的なメソッド、コンストラクタ、変換演算子、ローカル関数。recordが自動合成するメンバーやプロパティgetterの列挙ではない。
- 呼び出し欄は、対象ソース内でシンボルを解決できた直接の呼び出し式を示す。ラムダの本文にある呼び出しを含むが、ローカル関数の本体はその関数の行に分ける。
- デリゲートへメソッドグループを渡す関係、コールバックの実行タイミング、new式、BCL/Roslyn/SourceGenerateHelperへの呼び出し、生成文字列に書かれる実行時呼び出しはこの欄に含めない。
- 「—」は上記の対象となる直接呼び出しがないという意味であり、未使用メソッドという意味ではない。たとえばTargets経由のBuildUpdateやコールバックのStandardSourceBuilder.EmitMethodは詳細編の呼び出し図で補う。
- 定義の開始・終了行は検索用の目安。リンクは開始行へ移動する。ソース変更後はメソッド名で再確認する。
- 各行の「解説」は、そのメソッドの契約・分岐・データの役割を扱う節へ戻るリンク。短い補助メソッドやコンストラクタは、同じ役割のものをまとめた節へ移動する。

Source Generatorの入口、デリゲートによる結合、生成される呼び出しを含む全体関係は、[パイプライン](#pipeline)、[SQL解析](#sql)、[コード出力](#emission)、[Builder](#builders)の図を併用する。

対象はGenerator内166件、Shared内63件、合計229件の明示宣言。

### Smart.Data.Accessor.Generator/AccessorModelBuilder.cs

[処理の解説](#model)。CompleteModel、BuildSqlEmitCode、ResolveReferencesとその補助は[SQL解析の章](#sql)も参照。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [AccessorModelBuilder.BuildClassResult](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L56)<br>L56–L88 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [詳細2 §1](#model-section-1) |
| [AccessorModelBuilder.BuildSqlMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L90)<br>L90–L109 | [AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143) | — | [詳細3 §2](#sql-section-2) |
| [AccessorModelBuilder.MakeSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L111)<br>L111–L112 | [AccessorModelBuilder.ResolveSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L114)<br>[AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143) | — | [詳細3 §2](#sql-section-2) |
| [AccessorModelBuilder.ResolveSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L114)<br>L114–L141 | [AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143) | [AccessorModelBuilder.MakeSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L111) | [詳細3 §2](#sql-section-2) |
| [AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143)<br>L143–L283 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [AccessorModelBuilder.BuildSqlMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L90)<br>[AccessorModelBuilder.MakeSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L111)<br>[AccessorModelBuilder.ResolveSqlKey](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L114)<br>[AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[StringHelper.ContainsWholeWordIdentifier](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L16) | [詳細3 §2](#sql-section-2) |
| [AccessorModelBuilder.ResolveBindMarker](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L285)<br>L285–L297 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §3](#model-section-3) |
| [AccessorModelBuilder.ReportInvalidNamingValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L299)<br>L299–L310 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [NamingAttributeHelper.FindInvalid](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L27) | [詳細2 §3](#model-section-3) |
| [AccessorModelBuilder.ReportUndefinedEnumValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L312)<br>L312–L319 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233) | [EnumValueHelper.ToText](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L44) | [詳細2 §3](#model-section-3) |
| [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>L321–L1248 | [AccessorModelBuilder.BuildClassResult](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L56) | [AccessorModelBuilder.ResolveBindMarker](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L285)<br>[AccessorModelBuilder.ReportInvalidNamingValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L299)<br>[AccessorModelBuilder.ReportUndefinedEnumValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L312)<br>[AccessorModelBuilder.GetImplementationSignature](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1261)<br>[AccessorModelBuilder.CollectMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1266)<br>[AccessorModelBuilder.CollectInjectNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1296)<br>[AccessorModelBuilder.CollectImplicitNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1311)<br>[AccessorModelBuilder.IsValidExecuteReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1529)<br>[AccessorModelBuilder.HasUserDeclaredFieldOrProperty](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1540)<br>[AccessorModelBuilder.IsLikelyResolvableInjectType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1556)<br>[AccessorModelBuilder.ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591)<br>[AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>[AccessorModelBuilder.CreateSqlOffsetLocationFactory](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1929)<br>[AccessorModelBuilder.IsPocoParameter](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2208)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[AccessorModelBuilder.BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295)<br>[AccessorModelBuilder.PocoOutputBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2321)<br>[AccessorModelBuilder.HasDataMethodAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2333)<br>[AccessorModelBuilder.IsQueryBuilderAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2371)<br>[AccessorModelBuilder.IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2385)<br>[AccessorModelBuilder.IsReaderShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2390)<br>[AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)<br>[ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35)<br>[EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)<br>[MappingAttributeHelper.ResolveProfile](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L12)<br>[MappingAttributeHelper.BuildTypeMapLookup](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L26)<br>[MappingAttributeHelper.FindUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L70)<br>[NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13)<br>[ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140) | [詳細2 §2](#model-section-2) |
| [AccessorModelBuilder.IsWritable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1250)<br>L1250–L1256 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780) | — | [詳細2 §7.1](#model-section-7-1) |
| [AccessorModelBuilder.IsObsoleteError](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1258)<br>L1258–L1259 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233) | — | [詳細2 §7.1](#model-section-7-1) |
| [AccessorModelBuilder.GetImplementationSignature](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1261)<br>L1261–L1264 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §11](#model-section-11) |
| [AccessorModelBuilder.CollectMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1266)<br>L1266–L1282 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.AddMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1284) | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.AddMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1284)<br>L1284–L1294 | [AccessorModelBuilder.CollectMemberNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1266) | — | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.CollectInjectNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1296)<br>L1296–L1309 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.CollectImplicitNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1311)<br>L1311–L1361 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.EnumerateStaticMemberPaths](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1363)<br>[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7) | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.EnumerateStaticMemberPaths](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1363)<br>L1363–L1366 | [AccessorModelBuilder.CollectImplicitNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1311)<br>[AccessorModelBuilder.CollectPragmaImports](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1467) | — | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.ResolveReferences](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1368)<br>L1368–L1437 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [AccessorModelBuilder.IsResolvable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1439)<br>[AccessorModelBuilder.CollectPragmaImports](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1467) | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.IsResolvable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1439)<br>L1439–L1465 | [AccessorModelBuilder.ResolveReferences](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1368) | — | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.CollectPragmaImports](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1467)<br>L1467–L1527 | [AccessorModelBuilder.ResolveReferences](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1368) | [AccessorModelBuilder.EnumerateStaticMemberPaths](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1363) | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.IsValidExecuteReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1529)<br>L1529–L1538 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.HasUserDeclaredFieldOrProperty](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1540)<br>L1540–L1554 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §11](#model-section-11) |
| [AccessorModelBuilder.IsLikelyResolvableInjectType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1556)<br>L1556–L1569 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §11](#model-section-11) |
| [AccessorModelBuilder.IsReaderType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1571)<br>L1571–L1589 | [AccessorModelBuilder.ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591)<br>L1591–L1720 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.IsReaderType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1571)<br>[AccessorModelBuilder.IsDisallowedReturnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1724)<br>[AccessorModelBuilder.IsListLike](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1755) | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.IsDisallowedReturnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1724)<br>L1724–L1753 | [AccessorModelBuilder.ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.IsListLike](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1755)<br>L1755–L1778 | [AccessorModelBuilder.ClassifyReturn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1591) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>L1780–L1927 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.IsWritable](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1250)<br>[AccessorModelBuilder.IsObsoleteError](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1258)<br>[AccessorModelBuilder.ResolveConverterBinding（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1792)<br>[AccessorModelBuilder.CheckNonNullableDbNull（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1806)<br>[AccessorModelBuilder.BuildUnmappedRequiredColumn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2130)<br>[AccessorModelBuilder.ClassifyColumnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2140)<br>[AccessorSymbolExtensions.TryGetRecordPrimaryConstructor](../Smart.Data.Accessor.Generator/Helpers/AccessorSymbolExtensions.cs#L11)<br>[ColumnAttributeHelper.Read](../Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs#L14)<br>[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7) | [詳細2 §7](#model-section-7) |
| [AccessorModelBuilder.ResolveConverterBinding（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1792)<br>L1792–L1804 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780) | [AccessorModelBuilder.ClassifyColumnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2140)<br>[ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35) | [詳細2 §7.1](#model-section-7-1) |
| [AccessorModelBuilder.CheckNonNullableDbNull（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1806)<br>L1806–L1819 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780) | — | [詳細2 §7.1](#model-section-7-1) |
| [AccessorModelBuilder.CreateSqlOffsetLocationFactory](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1929)<br>L1929–L1955 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.TryBuildOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1957) | [詳細2 §10](#model-section-10) |
| [AccessorModelBuilder.TryBuildOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1957)<br>L1957–L2057 | [AccessorModelBuilder.CreateSqlOffsetLocationFactory](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1929) | [AccessorModelBuilder.TryBuildRawOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2059) | [詳細2 §10](#model-section-10) |
| [AccessorModelBuilder.TryBuildRawOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2059)<br>L2059–L2123 | [AccessorModelBuilder.TryBuildOffsetMap](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1957) | — | [詳細2 §10](#model-section-10) |
| [AccessorModelBuilder.BuildUnmappedRequiredColumn](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2130)<br>L2130–L2138 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780) | — | [詳細2 §7.1](#model-section-7-1) |
| [AccessorModelBuilder.ClassifyColumnType](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2140)<br>L2140–L2206 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>[AccessorModelBuilder.ResolveConverterBinding（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1792) | — | [詳細2 §7.3](#model-section-7-3) |
| [AccessorModelBuilder.IsPocoParameter](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2208)<br>L2208–L2231 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7) | [詳細2 §9](#model-section-9) |
| [AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>L2233–L2293 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.ReportUndefinedEnumValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L312)<br>[AccessorModelBuilder.IsObsoleteError](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1258)<br>[ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)<br>[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7)<br>[EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)<br>[NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [詳細2 §9](#model-section-9) |
| [AccessorModelBuilder.BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295)<br>L2295–L2317 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)<br>[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7)<br>[ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140) | [詳細2 §5.2](#model-section-5-2) |
| [AccessorModelBuilder.PocoOutputBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2321)<br>L2321–L2331 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §9](#model-section-9) |
| [AccessorModelBuilder.HasDataMethodAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2333)<br>L2333–L2352 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.IsQueryBuilderAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2371) | [詳細2 §4](#model-section-4) |
| [AccessorModelBuilder.ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354)<br>L2354–L2363 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[AccessorModelBuilder.TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675)<br>[AccessorModelBuilder.FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709) | [AccessorModelBuilder.CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365) | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365)<br>L2365–L2366 | [AccessorModelBuilder.ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354)<br>[AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[AccessorModelBuilder.TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675)<br>[AccessorModelBuilder.FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709) | — | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.TrimVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2368)<br>L2368–L2369 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[AccessorModelBuilder.FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709) | — | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.IsQueryBuilderAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2371)<br>L2371–L2383 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.HasDataMethodAttribute](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2333) | — | [詳細2 §4](#model-section-4) |
| [AccessorModelBuilder.IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2385)<br>L2385–L2388 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.IsReaderShape](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2390)<br>L2390–L2391 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | — | [詳細2 §6](#model-section-6) |
| [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>L2397–L2620 | [AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143)<br>[AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [AccessorModelBuilder.ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354)<br>[AccessorModelBuilder.CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365)<br>[AccessorModelBuilder.TrimVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2368)<br>[AccessorModelBuilder.BindImplicitProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2622)<br>[AccessorModelBuilder.FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709)<br>[StringHelper.ExtractRoot](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L9)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)<br>[NodeBuilder.CheckBraceBalance](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L37)<br>[NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120)<br>[SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20)<br>[SqlTokenNormalizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L7) | [詳細3 §3](#sql-section-3) |
| [AccessorModelBuilder.BindImplicitProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2622)<br>L2622–L2673 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [AccessorModelBuilder.TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675) | [詳細3 §3](#sql-section-3) |
| [AccessorModelBuilder.TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675)<br>L2675–L2698 | [AccessorModelBuilder.BindImplicitProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2622) | [AccessorModelBuilder.ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354)<br>[AccessorModelBuilder.CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365)<br>[AccessorModelBuilder.SkipWhiteSpace](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2700) | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.SkipWhiteSpace](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2700)<br>L2700–L2707 | [AccessorModelBuilder.TryReadImplicitName](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2675) | — | [詳細3 §7](#sql-section-7) |
| [AccessorModelBuilder.FindMemberBinding](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2709)<br>L2709–L2724 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [AccessorModelBuilder.ReadIdentifier](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2354)<br>[AccessorModelBuilder.CountVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2365)<br>[AccessorModelBuilder.TrimVerbatim](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2368) | [詳細3 §7](#sql-section-7) |

### Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs

[処理の解説](#emission)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>L17–L50 | [AccessorSourceBuilder.EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)<br>[AccessorSourceBuilder.EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)<br>[AccessorSourceBuilder.EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700) | [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>[CodeExpressionHelper.ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47) | [詳細4 §5.1](#emission-section-5-1) |
| [AccessorSourceBuilder.BuildOutputValueExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L52)<br>L52–L55 | [AccessorSourceBuilder.EmitOutputWriteback](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L746) | — | [詳細4 §7](#emission-section-7) |
| [AccessorSourceBuilder.BuildScalarReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L57)<br>L57–L65 | [AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | — | [詳細4 §5.2](#emission-section-5-2) |
| [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70)<br>L70–L136 | [DataAccessorGenerator.EmitAccessor](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L140) | [AccessorSourceBuilder.BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)<br>[AccessorSourceBuilder.EmitConstructor](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L258)<br>[AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)<br>[AccessorSourceBuilder.EmitRowMapperMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1103)<br>[AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340) | [詳細4 §1](#emission-section-1) |
| [AccessorSourceBuilder.BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)<br>L142–L189 | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70) | [AccessorSourceBuilder.ShortTypeName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L191)<br>[AccessorSourceBuilder.ContainsMappedPropertyName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L234)<br>[AccessorSourceBuilder.UniqueStructMemberName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L246) | [詳細4 §3](#emission-section-3) |
| [AccessorSourceBuilder.ShortTypeName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L191)<br>L191–L232 | [AccessorSourceBuilder.BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142) | — | [詳細4 §3](#emission-section-3) |
| [AccessorSourceBuilder.ContainsMappedPropertyName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L234)<br>L234–L244 | [AccessorSourceBuilder.BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)<br>[AccessorSourceBuilder.UniqueStructMemberName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L246) | — | [詳細4 §3](#emission-section-3) |
| [AccessorSourceBuilder.UniqueStructMemberName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L246)<br>L246–L256 | [AccessorSourceBuilder.BuildMethodMappings](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L142)<br>[AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340) | [AccessorSourceBuilder.ContainsMappedPropertyName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L234) | [詳細4 §3](#emission-section-3) |
| [AccessorSourceBuilder.EmitConstructor](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L258)<br>L258–L330 | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70) | — | [詳細4 §2](#emission-section-2) |
| [AccessorSourceBuilder.IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L332)<br>L332–L335 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375) | — | [詳細4 §4](#emission-section-4) |
| [AccessorSourceBuilder.IsReaderShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L337)<br>L337–L338 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)<br>[AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | — | [詳細4 §4](#emission-section-4) |
| [AccessorSourceBuilder.AppendCodeLines](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L340)<br>L340–L367 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375) | — | [詳細4 §4](#emission-section-4) |
| [AccessorSourceBuilder.EmitAwaitUsing](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L369)<br>L369–L372 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)<br>[AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | — | [詳細4 §4.1](#emission-section-4-1) |
| [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)<br>L375–L636 | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70) | [AccessorSourceBuilder.IsAsyncShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L332)<br>[AccessorSourceBuilder.IsReaderShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L337)<br>[AccessorSourceBuilder.AppendCodeLines](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L340)<br>[AccessorSourceBuilder.EmitAwaitUsing](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L369)<br>[AccessorSourceBuilder.EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)<br>[AccessorSourceBuilder.EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700)<br>[AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §4](#emission-section-4) |
| [AccessorSourceBuilder.EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)<br>L639–L684 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375) | [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>[AccessorSourceBuilder.EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §5.1](#emission-section-5-1) |
| [AccessorSourceBuilder.EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)<br>L686–L698 | [AccessorSourceBuilder.EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)<br>[AccessorSourceBuilder.EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700) | [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §5.1](#emission-section-5-1) |
| [AccessorSourceBuilder.EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700)<br>L700–L744 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375) | [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>[AccessorSourceBuilder.EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §5.1](#emission-section-5-1) |
| [AccessorSourceBuilder.EmitOutputWriteback](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L746)<br>L746–L766 | [AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | [AccessorSourceBuilder.BuildOutputValueExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L52) | [詳細4 §7](#emission-section-7) |
| [AccessorSourceBuilder.EmitReaderInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L768)<br>L768–L799 | [AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | [AccessorSourceBuilder.CommandBehaviorText](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L813) | [詳細4 §6.3](#emission-section-6-3) |
| [AccessorSourceBuilder.CommandBehaviorText](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L813)<br>L813–L842 | [AccessorSourceBuilder.EmitReaderInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L768) | — | [詳細4 §6.3](#emission-section-6-3) |
| [AccessorSourceBuilder.QueryReaderBehavior](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L844)<br>L844–L847 | [AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849) | — | [詳細4 §6.2](#emission-section-6-2) |
| [AccessorSourceBuilder.EmitInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L849)<br>L849–L1048 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375) | [AccessorSourceBuilder.BuildScalarReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L57)<br>[AccessorSourceBuilder.IsReaderShape](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L337)<br>[AccessorSourceBuilder.EmitAwaitUsing](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L369)<br>[AccessorSourceBuilder.EmitOutputWriteback](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L746)<br>[AccessorSourceBuilder.EmitReaderInvocation](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L768)<br>[AccessorSourceBuilder.QueryReaderBehavior](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L844) | [詳細4 §6](#emission-section-6) |
| [AccessorSourceBuilder.BuildColumnReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1050)<br>L1050–L1101 | [AccessorSourceBuilder.EmitRowMapperMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1103) | — | [詳細4 §8](#emission-section-8) |
| [AccessorSourceBuilder.EmitRowMapperMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1103)<br>L1103–L1223 | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70) | [AccessorSourceBuilder.BuildColumnReadExpression](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1050) | [詳細4 §8](#emission-section-8) |
| [AccessorSourceBuilder.ComputeSamplingHash](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1251)<br>L1251–L1260 | [AccessorSourceBuilder.CountSamplingCollisions](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1279)<br>[AccessorSourceBuilder.EmitHashMatchMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1442) | — | [詳細4 §9.3](#emission-section-9-3) |
| [AccessorSourceBuilder.IsSamplingTripleSafe](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1262)<br>L1262–L1277 | [AccessorSourceBuilder.SelectSamplingTriple](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1293) | — | [詳細4 §9.3](#emission-section-9-3) |
| [AccessorSourceBuilder.CountSamplingCollisions](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1279)<br>L1279–L1291 | [AccessorSourceBuilder.SelectSamplingTriple](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1293) | [AccessorSourceBuilder.ComputeSamplingHash](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1251) | [詳細4 §9.3](#emission-section-9-3) |
| [AccessorSourceBuilder.SelectSamplingTriple](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1293)<br>L1293–L1338 | [AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340) | [AccessorSourceBuilder.IsSamplingTripleSafe](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1262)<br>[AccessorSourceBuilder.CountSamplingCollisions](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1279) | [詳細4 §9.3](#emission-section-9-3) |
| [AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340)<br>L1340–L1440 | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70) | [AccessorSourceBuilder.UniqueStructMemberName](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L246)<br>[AccessorSourceBuilder.SelectSamplingTriple](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1293)<br>[AccessorSourceBuilder.EmitHashMatchMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1442)<br>[AccessorSourceBuilder.EmitDirectComparisonFromBody](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1503) | [詳細4 §9](#emission-section-9) |
| [AccessorSourceBuilder.EmitHashMatchMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1442)<br>L1442–L1501 | [AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340) | [AccessorSourceBuilder.ComputeSamplingHash](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1251)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §9.3](#emission-section-9-3) |
| [AccessorSourceBuilder.EmitDirectComparisonFromBody](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1503)<br>L1503–L1556 | [AccessorSourceBuilder.EmitOrdinalCacheStruct](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1340) | [CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細4 §9.2](#emission-section-9-2) |

### Smart.Data.Accessor.Generator/Assembly.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [Index.Index](../Smart.Data.Accessor.Generator/Assembly.cs#L24)<br>L24–L27 | — | — | [詳細6 §10](#reference-section-10) |
| [Index.operator Index](../Smart.Data.Accessor.Generator/Assembly.cs#L29)<br>L29–L29 | — | — | [詳細6 §10](#reference-section-10) |
| [Index.GetOffset](../Smart.Data.Accessor.Generator/Assembly.cs#L31)<br>L31–L31 | [Range.GetOffsetAndLength](../Smart.Data.Accessor.Generator/Assembly.cs#L47) | — | [詳細6 §10](#reference-section-10) |
| [Range.Range](../Smart.Data.Accessor.Generator/Assembly.cs#L41)<br>L41–L45 | — | — | [詳細6 §10](#reference-section-10) |
| [Range.GetOffsetAndLength](../Smart.Data.Accessor.Generator/Assembly.cs#L47)<br>L47–L52 | — | [Index.GetOffset](../Smart.Data.Accessor.Generator/Assembly.cs#L31) | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [QueryBuilderGenerator.Initialize](../Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs#L15)<br>L15–L31 | — | [StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29)<br>[SourceOutput.Emit](../Smart.Data.Accessor.Shared/Builders/SourceOutput.cs#L11) | [詳細5 §3](#builders-section-3) |

### Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29)<br>L29–L55 | [QueryBuilderGenerator.Initialize](../Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs#L15) | [ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22)<br>[ClassScanner.EnumerateMethods](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L47)<br>[MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17) | [詳細5 §3](#builders-section-3) |
| [StandardModelBuilder.BuildInsert](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L57)<br>L57–L58 | — | — | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildUpdate](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L60)<br>L60–L73 | — | [ColumnFlagsExtensions.IsKey](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L25) | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildDelete](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L75)<br>L75–L82 | — | [ColumnFlagsExtensions.IsKey](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L25) | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildCount](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L84)<br>L84–L85 | — | — | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildTruncate](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L87)<br>L87–L88 | — | — | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildSelect](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L90)<br>L90–L97 | — | — | [詳細5 §5](#builders-section-5) |
| [StandardModelBuilder.BuildSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L99)<br>L99–L110 | — | [ColumnFlagsExtensions.IsKey](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L25) | [詳細5 §5](#builders-section-5) |

### Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14)<br>L14–L44 | — | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76)<br>[StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>[StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188)<br>[StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[SqlEmit.OpenMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L15)<br>[SqlEmit.CloseMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L30)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35) | [詳細5 §6](#builders-section-6) |
| [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>L46–L74 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[ColumnFlagsExtensions.IsDatabaseManaged](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L27)<br>[SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43)<br>[SqlEmit.MemberAccess](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L48) | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76)<br>L76–L123 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[ColumnFlagsExtensions.IsKey](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L25)<br>[ColumnFlagsExtensions.IsDatabaseManaged](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L27)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38)<br>[SqlEmit.MemberAccess](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L48) | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>L125–L150 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>L152–L186 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[StandardSourceBuilder.AppendPaging](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L223)<br>[ParameterFlagsExtensions.IsLimit](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L28)<br>[ParameterFlagsExtensions.IsOffset](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L30)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188)<br>L188–L219 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>[SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.Quote](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L221)<br>L221–L221 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14)<br>[StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76)<br>[StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>[StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188) | — | [詳細5 §6.1](#builders-section-6-1) |
| [StandardSourceBuilder.AppendPaging](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L223)<br>L223–L233 | [StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152) | — | [詳細5 §6.1](#builders-section-6-1) |

### Smart.Data.Accessor.Generator/DataAccessorGenerator.cs

[処理の解説](#pipeline)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26)<br>L26–L119 | — | [AccessorModelBuilder.BuildClassResult](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L56)<br>[AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143)<br>[AccessorModelBuilder.ResolveReferences](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1368)<br>[DataAccessorGenerator.SelectOption](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L121)<br>[DataAccessorGenerator.EmitAccessor](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L140)<br>[DataAccessorGenerator.SelectAccessors](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L154)<br>[DataAccessorGenerator.SelectDiagnostics](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L168)<br>[DataAccessorGenerator.CreateRegistryEntry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L196)<br>[DataAccessorGenerator.EmitRegistry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L210)<br>[DataAccessorGenerator.EmitRegistrations](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L273)<br>[RegistrationModelBuilder.BuildMethodResult](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L17) | [詳細1 §2](#pipeline-section-2) |
| [DataAccessorGenerator.SelectOption](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L121)<br>L121–L138 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | — | [詳細1 §2.1](#pipeline-section-2-1) |
| [DataAccessorGenerator.EmitAccessor](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L140)<br>L140–L144 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [AccessorSourceBuilder.Emit](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L70)<br>[DataAccessorGenerator.GetHintName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L148) | [詳細1 §4](#pipeline-section-4) |
| [DataAccessorGenerator.GetHintName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L148)<br>L148–L149 | [DataAccessorGenerator.EmitAccessor](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L140)<br>[DataAccessorGenerator.SelectAccessors](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L154)<br>[DataAccessorGenerator.FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173) | — | [詳細1 §3](#pipeline-section-3) |
| [DataAccessorGenerator.GetClassName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L151)<br>L151–L152 | [DataAccessorGenerator.FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173)<br>[DataAccessorGenerator.EmitRegistrations](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L273) | — | [詳細1 §3](#pipeline-section-3) |
| [DataAccessorGenerator.SelectAccessors](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L154)<br>L154–L166 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [DataAccessorGenerator.GetHintName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L148)<br>[DataAccessorGenerator.FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173) | [詳細1 §3](#pipeline-section-3) |
| [DataAccessorGenerator.SelectDiagnostics](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L168)<br>L168–L171 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [DataAccessorGenerator.FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173) | [詳細1 §3](#pipeline-section-3) |
| [DataAccessorGenerator.FindHintNameCollisions](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L173)<br>L173–L194 | [DataAccessorGenerator.SelectAccessors](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L154)<br>[DataAccessorGenerator.SelectDiagnostics](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L168) | [DataAccessorGenerator.GetHintName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L148)<br>[DataAccessorGenerator.GetClassName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L151) | [詳細1 §3](#pipeline-section-3) |
| [DataAccessorGenerator.CreateRegistryEntry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L196)<br>L196–L208 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | — | [詳細1 §5](#pipeline-section-5) |
| [DataAccessorGenerator.EmitRegistry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L210)<br>L210–L217 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [DataAccessorGenerator.EmitRegistryInitializer](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L227) | [詳細1 §5](#pipeline-section-5) |
| [DataAccessorGenerator.EmitRegistryInitializer](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L227)<br>L227–L257 | [DataAccessorGenerator.EmitRegistry](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L210) | [DataAccessorGenerator.EnumerateDependencyTypes](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L259) | [詳細1 §5](#pipeline-section-5) |
| [DataAccessorGenerator.EnumerateDependencyTypes](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L259)<br>L259–L271 | [DataAccessorGenerator.EmitRegistryInitializer](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L227)<br>[DataAccessorGenerator.EmitRegistrationMethod](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L364) | — | [詳細1 §5](#pipeline-section-5) |
| [DataAccessorGenerator.EmitRegistrations](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L273)<br>L273–L328 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [DataAccessorGenerator.GetClassName](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L151)<br>[DataAccessorGenerator.EmitRegistrationClass](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L330) | [詳細1 §7](#pipeline-section-7) |
| [DataAccessorGenerator.EmitRegistrationClass](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L330)<br>L330–L362 | [DataAccessorGenerator.EmitRegistrations](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L273) | [DataAccessorGenerator.EmitRegistrationMethod](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L364) | [詳細1 §7](#pipeline-section-7) |
| [DataAccessorGenerator.EmitRegistrationMethod](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L364)<br>L364–L407 | [DataAccessorGenerator.EmitRegistrationClass](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L330) | [DataAccessorGenerator.EnumerateDependencyTypes](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L259)<br>[DataAccessorGenerator.IsRegistrationTarget](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L409) | [詳細1 §7](#pipeline-section-7) |
| [DataAccessorGenerator.IsRegistrationTarget](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L409)<br>L409–L425 | [DataAccessorGenerator.EmitRegistrationMethod](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L364) | — | [詳細1 §7](#pipeline-section-7) |

### Smart.Data.Accessor.Generator/Helpers/AccessorSymbolExtensions.cs

[処理の解説](#model)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [AccessorSymbolExtensions.TryGetRecordPrimaryConstructor](../Smart.Data.Accessor.Generator/Helpers/AccessorSymbolExtensions.cs#L11)<br>L11–L30 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780) | — | [詳細2 §7.2](#model-section-7-2) |

### Smart.Data.Accessor.Generator/Helpers/StringHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [StringHelper.ExtractRoot](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L9)<br>L9–L13 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | — | [詳細6 §9](#reference-section-9) |
| [StringHelper.ContainsWholeWordIdentifier](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L16)<br>L16–L35 | [AccessorModelBuilder.CompleteModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L143) | [StringHelper.IsIdentifierChar](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L37) | [詳細6 §9](#reference-section-9) |
| [StringHelper.IsIdentifierChar](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L37)<br>L37–L37 | [StringHelper.ContainsWholeWordIdentifier](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L16) | — | [詳細6 §9](#reference-section-9) |

### Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs

[処理の解説](#pipeline)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [RegistrationModelBuilder.BuildMethodResult](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L17)<br>L17–L85 | [DataAccessorGenerator.Initialize](../Smart.Data.Accessor.Generator/DataAccessorGenerator.cs#L26) | [RegistrationModelBuilder.IsValidDefinition](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L87) | [詳細1 §6](#pipeline-section-6) |
| [RegistrationModelBuilder.IsValidDefinition](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L87)<br>L87–L97 | [RegistrationModelBuilder.BuildMethodResult](../Smart.Data.Accessor.Generator/RegistrationModelBuilder.cs#L17) | — | [詳細1 §6](#pipeline-section-6) |

### Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [NodeEmitter.EmitResult.EmitResult](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L34)<br>L34–L48 | — | — | [詳細3 §6](#sql-section-6) |
| [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L73)<br>L73–L74 | — | [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | [詳細3 §6](#sql-section-6) |
| [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L76)<br>L76–L80 | — | [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | [詳細3 §6](#sql-section-6) |
| [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)<br>L82–L205 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L73)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L76) | [StringHelper.ExtractRoot](../Smart.Data.Accessor.Generator/Helpers/StringHelper.cs#L9)<br>[NodeEmitter.EmitParamLine（local）](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L100)<br>[NodeEmitter.InParameters](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L207)<br>[CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>[CodeExpressionHelper.ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細3 §6](#sql-section-6) |
| [NodeEmitter.EmitParamLine（local）](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L100)<br>L100–L104 | [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | — | [詳細3 §6](#sql-section-6) |
| [NodeEmitter.InParameters](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L207)<br>L207–L213 | [NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | [CodeExpressionHelper.DbTypeSizeArgs](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L20)<br>[CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | [詳細3 §6.2](#sql-section-6-2) |

### Smart.Data.Accessor.Generator/Sql/Nodes/CodeNode.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [CodeNode.CodeNode](../Smart.Data.Accessor.Generator/Sql/Nodes/CodeNode.cs#L7)<br>L7–L10 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [NodeBuilder.NodeBuilder](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L23)<br>L23–L26 | — | — | [詳細3 §5](#sql-section-5) |
| [NodeBuilder.CheckBraceBalance](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L37)<br>L37–L78 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [NodeBuilder.SkipLiteral](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L80) | [詳細3 §5.2](#sql-section-5-2) |
| [NodeBuilder.SkipLiteral](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L80)<br>L80–L95 | [NodeBuilder.CheckBraceBalance](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L37) | — | [詳細3 §5.2](#sql-section-5-2) |
| [NodeBuilder.NextToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L97)<br>L97–L97 | [NodeBuilder.SkipToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L241) | — | [詳細3 §5.1](#sql-section-5-1) |
| [NodeBuilder.Flush](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L99)<br>L99–L106 | [NodeBuilder.AddPragmaNode](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L108)<br>[NodeBuilder.AddBody](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L114)<br>[NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120) | — | [詳細3 §5](#sql-section-5) |
| [NodeBuilder.AddPragmaNode](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L108)<br>L108–L112 | [NodeBuilder.ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192) | [NodeBuilder.Flush](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L99) | [詳細3 §5](#sql-section-5) |
| [NodeBuilder.AddBody](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L114)<br>L114–L118 | [NodeBuilder.ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192) | [NodeBuilder.Flush](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L99) | [詳細3 §5](#sql-section-5) |
| [NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120)<br>L120–L159 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [NodeBuilder.Flush](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L99)<br>[NodeBuilder.TrimBodyEdges](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L161)<br>[NodeBuilder.ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192) | [詳細3 §5](#sql-section-5) |
| [NodeBuilder.TrimBodyEdges](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L161)<br>L161–L190 | [NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120) | — | [詳細3 §5.1](#sql-section-5-1) |
| [NodeBuilder.ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192)<br>L192–L239 | [NodeBuilder.Build](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L120) | [NodeBuilder.AddPragmaNode](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L108)<br>[NodeBuilder.AddBody](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L114)<br>[NodeBuilder.SkipToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L241) | [詳細3 §5.1](#sql-section-5-1) |
| [NodeBuilder.SkipToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L241)<br>L241–L273 | [NodeBuilder.ParseComment](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L192) | [NodeBuilder.NextToken](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBuilder.cs#L97) | [詳細3 §5.1](#sql-section-5-1) |

### Smart.Data.Accessor.Generator/Sql/Nodes/ParameterNode.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ParameterNode.ParameterNode](../Smart.Data.Accessor.Generator/Sql/Nodes/ParameterNode.cs#L9)<br>L9–L13 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Sql/Nodes/RawSqlNode.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [RawSqlNode.RawSqlNode](../Smart.Data.Accessor.Generator/Sql/Nodes/RawSqlNode.cs#L7)<br>L7–L10 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Sql/Nodes/SqlNode.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SqlNode.SqlNode](../Smart.Data.Accessor.Generator/Sql/Nodes/SqlNode.cs#L7)<br>L7–L10 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Sql/Nodes/UsingNode.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [UsingNode.UsingNode](../Smart.Data.Accessor.Generator/Sql/Nodes/UsingNode.cs#L9)<br>L9–L13 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SqlTokenizer.SqlTokenizer](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L15)<br>L15–L18 | — | — | [詳細3 §4](#sql-section-4) |
| [SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20)<br>L20–L36 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [SqlTokenizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L39)<br>[SqlTokenizer.Peek2Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L114)<br>[SqlTokenizer.Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192) | [詳細3 §4](#sql-section-4) |
| [SqlTokenizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L39)<br>L39–L101 | [SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20) | [SqlTokenizer.TryFindLastTokenTypeWithoutComment（local）](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L87) | [詳細3 §4.2](#sql-section-4-2) |
| [SqlTokenizer.TryFindLastTokenTypeWithoutComment（local）](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L87)<br>L87–L100 | [SqlTokenizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L39) | — | [詳細3 §4.2](#sql-section-4-2) |
| [SqlTokenizer.AddToken](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L103)<br>L103–L112 | [SqlTokenizer.Peek2Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L114)<br>[SqlTokenizer.Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192) | — | [詳細3 §4](#sql-section-4) |
| [SqlTokenizer.Peek2Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L114)<br>L114–L190 | [SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20) | [SqlTokenizer.AddToken](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L103)<br>[SqlTokenizer.Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192) | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizer.Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192)<br>L192–L265 | [SqlTokenizer.Tokenize](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L20)<br>[SqlTokenizer.Peek2Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L114) | [SqlTokenizer.AddToken](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L103)<br>[SqlTokenizer.IsBlockChar](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L267) | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizer.IsBlockChar](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L267)<br>L267–L286 | [SqlTokenizer.Peek1Chars](../Smart.Data.Accessor.Generator/Sql/SqlTokenizer.cs#L192) | — | [詳細3 §4.1](#sql-section-4-1) |

### Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SqlTokenizerException.SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs#L24)<br>L24–L26 | — | — | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizerException.SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs#L28)<br>L28–L31 | — | — | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizerException.SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs#L33)<br>L33–L37 | — | — | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizerException.SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs#L39)<br>L39–L44 | — | — | [詳細3 §4.1](#sql-section-4-1) |
| [SqlTokenizerException.SqlTokenizerException](../Smart.Data.Accessor.Generator/Sql/SqlTokenizerException.cs#L46)<br>L46–L49 | — | — | [詳細3 §4.1](#sql-section-4-1) |

### Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SqlTokenNormalizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L7)<br>L7–L68 | [AccessorModelBuilder.BuildSqlEmitCode](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2397) | [SqlTokenNormalizer.TryFindLastTokenTypeWithoutComment（local）](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L54) | [詳細3 §4.2](#sql-section-4-2) |
| [SqlTokenNormalizer.TryFindLastTokenTypeWithoutComment（local）](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L54)<br>L54–L67 | [SqlTokenNormalizer.Normalize](../Smart.Data.Accessor.Generator/Sql/SqlTokenNormalizer.cs#L7) | — | [詳細3 §4.2](#sql-section-4-2) |

### Smart.Data.Accessor.Generator/Sql/Token.cs

[処理の解説](#sql)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [Token.Token](../Smart.Data.Accessor.Generator/Sql/Token.cs#L9)<br>L9–L13 | — | — | [詳細6 §10](#reference-section-10) |

### Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs

[処理の解説](#model)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)<br>L13–L33 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[AccessorModelBuilder.BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295)<br>[ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35) | — | [詳細2 §8](#model-section-8) |
| [ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35)<br>L35–L48 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.ResolveConverterBinding（local）](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1792) | [ValueBindingDiagnostics.Report](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L13)<br>[ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174) | [詳細2 §8](#model-section-8) |

### Smart.Data.Accessor.Shared/Builders/ClassScanner.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22)<br>L22–L45 | [StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29) | [ClassScanner.ResolveBindMarker](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L112)<br>[MappingAttributeHelper.ResolveProfile](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L12)<br>[MappingAttributeHelper.BuildTypeMapLookup](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L26)<br>[NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13) | [詳細5 §3](#builders-section-3) |
| [ClassScanner.EnumerateMethods](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L47)<br>L47–L110 | [StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29) | [ClassScanner.ResolveBindMarker](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L112)<br>[NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13) | [詳細5 §3](#builders-section-3) |
| [ClassScanner.ResolveBindMarker](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L112)<br>L112–L124 | [ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22)<br>[ClassScanner.EnumerateMethods](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L47) | — | [詳細5 §3](#builders-section-3) |

### Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ColumnFlagsExtensions.IsKey](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L25)<br>L25–L25 | [StandardModelBuilder.BuildUpdate](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L60)<br>[StandardModelBuilder.BuildDelete](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L75)<br>[StandardModelBuilder.BuildSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L99)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76) | — | [詳細5 §7](#builders-section-7) |
| [ColumnFlagsExtensions.IsDatabaseManaged](../Smart.Data.Accessor.Shared/Builders/ColumnBinding.cs#L27)<br>L27–L27 | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76) | — | [詳細5 §7](#builders-section-7) |

### Smart.Data.Accessor.Shared/Builders/MethodResolver.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17)<br>L17–L81 | [StandardModelBuilder.Build](../Smart.Data.Accessor.Generator/Builders/StandardModelBuilder.cs#L29) | [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83)<br>[MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153)<br>[MethodResolver.ReadEntityColumns](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L213)<br>[MethodResolver.EntityTableName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L251)<br>[MethodResolver.HasAttribute](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L258)<br>[NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | [詳細5 §4](#builders-section-4) |
| [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83)<br>L83–L136 | [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17) | [MethodResolver.FindColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L138)<br>[MethodResolver.IsSameValueType](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L150)<br>[MethodResolver.ColumnName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L244)<br>[MethodResolver.HasAttribute](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L258)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17)<br>[ValueBindingResolver.HasValueAttributes](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L121) | [詳細5 §4.1](#builders-section-4-1) |
| [MethodResolver.FindColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L138)<br>L138–L148 | [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83) | — | [詳細5 §4.1](#builders-section-4-1) |
| [MethodResolver.IsSameValueType](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L150)<br>L150–L151 | [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83) | [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | [詳細5 §4.1](#builders-section-4-1) |
| [MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153)<br>L153–L194 | [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17) | [MethodResolver.IsConverterProblem](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L196)<br>[MethodResolver.ToDiagnostic](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L199)<br>[MappingAttributeHelper.TryGetTypeMap](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L94)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [詳細5 §4.2](#builders-section-4-2) |
| [MethodResolver.IsConverterProblem](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L196)<br>L196–L197 | [MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153) | — | [詳細5 §4.2](#builders-section-4-2) |
| [MethodResolver.ToDiagnostic](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L199)<br>L199–L209 | [MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153) | — | [詳細5 §4.2](#builders-section-4-2) |
| [MethodResolver.ReadEntityColumns](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L213)<br>L213–L240 | [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17) | [ColumnAttributeHelper.Read](../Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs#L14)<br>[EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7) | [詳細5 §4.2](#builders-section-4-2) |
| [MethodResolver.ColumnName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L244)<br>L244–L247 | [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83) | [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | [詳細5 §4](#builders-section-4) |
| [MethodResolver.EntityTableName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L251)<br>L251–L254 | [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17) | — | [詳細5 §4](#builders-section-4) |
| [MethodResolver.HasAttribute](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L258)<br>L258–L259 | [MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17)<br>[MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83) | — | [詳細5 §4.1](#builders-section-4-1) |

### Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ParameterFlagsExtensions.IsLimit](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L28)<br>L28–L28 | [StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32) | — | [詳細5 §7](#builders-section-7) |
| [ParameterFlagsExtensions.IsOffset](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L30)<br>L30–L30 | [StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32) | — | [詳細5 §7](#builders-section-7) |

### Smart.Data.Accessor.Shared/Builders/SourceOutput.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SourceOutput.Emit](../Smart.Data.Accessor.Shared/Builders/SourceOutput.cs#L11)<br>L11–L59 | [QueryBuilderGenerator.Initialize](../Smart.Data.Accessor.Generator/Builders/QueryBuilderGenerator.cs#L15) | — | [詳細5 §6](#builders-section-6) |

### Smart.Data.Accessor.Shared/Builders/SqlEmit.cs

[処理の解説](#builders)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [SqlEmit.OpenMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L15)<br>L15–L28 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | — | [詳細5 §7](#builders-section-7) |
| [SqlEmit.CloseMethod](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L30)<br>L30–L30 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14) | — | [詳細5 §7](#builders-section-7) |
| [SqlEmit.BindParams](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L32)<br>L32–L33 | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>[StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188) | [ParameterFlagsExtensions.IsLimit](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L28)<br>[ParameterFlagsExtensions.IsOffset](../Smart.Data.Accessor.Shared/Builders/ParameterBinding.cs#L30) | [詳細5 §7](#builders-section-7) |
| [SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>L35–L36 | [StandardSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L14)<br>[StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76)<br>[StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>[StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188) | [CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細5 §7](#builders-section-7) |
| [SqlEmit.EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38)<br>L38–L41 | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76) | [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細5 §7](#builders-section-7) |
| [SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43)<br>L43–L46 | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitDelete](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L125)<br>[StandardSourceBuilder.EmitSelect](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L152)<br>[StandardSourceBuilder.EmitSelectSingle](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L188) | [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>[CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60) | [詳細5 §7](#builders-section-7) |
| [SqlEmit.MemberAccess](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L48)<br>L48–L49 | [StandardSourceBuilder.EmitInsert](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L46)<br>[StandardSourceBuilder.EmitUpdate](../Smart.Data.Accessor.Generator/Builders/StandardSourceBuilder.cs#L76) | — | [詳細5 §7](#builders-section-7) |

### Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [CodeExpressionHelper.AddInParameterConverter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L12)<br>L12–L13 | [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | — | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.EnumCastValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L15)<br>L15–L18 | [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>[CodeExpressionHelper.ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47) | — | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.DbTypeSizeArgs](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L20)<br>L20–L29 | [NodeEmitter.InParameters](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L207)<br>[CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | [CodeExpressionHelper.SizeArg](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L31) | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.SizeArg](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L31)<br>L31–L32 | [CodeExpressionHelper.DbTypeSizeArgs](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L20)<br>[CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34) | — | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.InParameter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L34)<br>L34–L45 | [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)<br>[NodeEmitter.InParameters](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L207)<br>[SqlEmit.EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | [CodeExpressionHelper.AddInParameterConverter](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L12)<br>[CodeExpressionHelper.EnumCastValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L15)<br>[CodeExpressionHelper.DbTypeSizeArgs](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L20)<br>[CodeExpressionHelper.SizeArg](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L31) | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.ConvertedValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L47)<br>L47–L58 | [AccessorSourceBuilder.EmitDirectedParameter](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L17)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82) | [CodeExpressionHelper.EnumCastValue](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L15) | [詳細6 §8](#reference-section-8) |
| [CodeExpressionHelper.StringLiteral](../Smart.Data.Accessor.Shared/Helpers/CodeExpressionHelper.cs#L60)<br>L60–L89 | [AccessorSourceBuilder.EmitMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L375)<br>[AccessorSourceBuilder.EmitDirectSqlSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L639)<br>[AccessorSourceBuilder.EmitPocoProperties](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L686)<br>[AccessorSourceBuilder.EmitProcedureSetup](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L700)<br>[AccessorSourceBuilder.EmitHashMatchMethod](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1442)<br>[AccessorSourceBuilder.EmitDirectComparisonFromBody](../Smart.Data.Accessor.Generator/AccessorSourceBuilder.cs#L1503)<br>[NodeEmitter.Emit](../Smart.Data.Accessor.Generator/Sql/NodeEmitter.cs#L82)<br>[SqlEmit.EmitCommandText](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L35)<br>[SqlEmit.EmitColumnParameter](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L38)<br>[SqlEmit.EmitValueParamBinding](../Smart.Data.Accessor.Shared/Builders/SqlEmit.cs#L43) | — | [詳細6 §8](#reference-section-8) |

### Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ColumnAttributeHelper.Read](../Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs#L14)<br>L14–L41 | [AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>[MethodResolver.ReadEntityColumns](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L213) | [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | [詳細6 §7.1](#reference-section-7-1) |

### Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ConverterScopeHelper.TryGetHandlerConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L19)<br>L19–L38 | [ConverterScopeHelper.CollectHandlerConverters](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L40)<br>[ValueBindingResolver.HasValueAttributes](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L121) | — | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.CollectHandlerConverters](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L40)<br>L40–L51 | [ConverterScopeHelper.FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53)<br>[ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174) | [ConverterScopeHelper.TryGetHandlerConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L19) | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53)<br>L53–L66 | [ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174) | [ConverterScopeHelper.CollectHandlerConverters](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L40)<br>[ConverterScopeHelper.TryGetConverterTypes](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L68)<br>[ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.TryGetConverterTypes](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L68)<br>L68–L81 | [ConverterScopeHelper.FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53)<br>[ValueBindingResolver.Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206) | — | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83)<br>L83–L87 | [MethodResolver.IsSameValueType](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L150)<br>[ConverterScopeHelper.FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53)<br>[ConverterScopeHelper.ClrMatchesValueType](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L91)<br>[MappingAttributeHelper.CollectTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L39)<br>[MappingAttributeHelper.TryGetTypeMap](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L94)<br>[ValueBindingResolver.InferDbTypeExpression](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L269) | — | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.ClrMatchesValueType](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L91)<br>L91–L92 | [ValueBindingResolver.Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206) | [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.HasCallableConversionMethods](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L94)<br>L94–L95 | [ValueBindingResolver.Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206) | [ConverterScopeHelper.HasCallableStatic](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L97) | [詳細6 §7.4](#reference-section-7-4) |
| [ConverterScopeHelper.HasCallableStatic](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L97)<br>L97–L101 | [ConverterScopeHelper.HasCallableConversionMethods](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L94) | — | [詳細6 §7.4](#reference-section-7-4) |

### Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [EntityPropertyHelper.GetInstanceProperties](../Smart.Data.Accessor.Shared/Helpers/EntityPropertyHelper.cs#L7)<br>L7–L45 | [AccessorModelBuilder.CollectImplicitNames](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1311)<br>[AccessorModelBuilder.BuildColumnInfos](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L1780)<br>[AccessorModelBuilder.IsPocoParameter](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2208)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[AccessorModelBuilder.BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295)<br>[MethodResolver.ReadEntityColumns](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L213) | — | [詳細6 §7.1](#reference-section-7-1) |

### Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)<br>L9–L42 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[MappingAttributeHelper.CollectTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L39)<br>[MappingAttributeHelper.CollectUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L81)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [EnumValueHelper.ToInt64](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L47) | [詳細6 §9](#reference-section-9) |
| [EnumValueHelper.ToText](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L44)<br>L44–L45 | [AccessorModelBuilder.ReportUndefinedEnumValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L312)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [EnumValueHelper.ToInt64](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L47) | [詳細6 §9](#reference-section-9) |
| [EnumValueHelper.ToInt64](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L47)<br>L47–L48 | [EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)<br>[EnumValueHelper.ToText](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L44) | — | [詳細6 §9](#reference-section-9) |

### Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [MappingAttributeHelper.ResolveProfile](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L12)<br>L12–L24 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22) | — | [詳細6 §7.3](#reference-section-7-3) |
| [MappingAttributeHelper.BuildTypeMapLookup](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L26)<br>L26–L37 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22) | [MappingAttributeHelper.CollectTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L39) | [詳細6 §7.3](#reference-section-7-3) |
| [MappingAttributeHelper.CollectTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L39)<br>L39–L68 | [MappingAttributeHelper.BuildTypeMapLookup](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L26) | [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83)<br>[EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9) | [詳細6 §7.3](#reference-section-7-3) |
| [MappingAttributeHelper.FindUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L70)<br>L70–L79 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321) | [MappingAttributeHelper.CollectUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L81) | [詳細6 §7.3](#reference-section-7-3) |
| [MappingAttributeHelper.CollectUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L81)<br>L81–L92 | [MappingAttributeHelper.FindUndefinedTypeMaps](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L70) | [EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9) | [詳細6 §7.3](#reference-section-7-3) |
| [MappingAttributeHelper.TryGetTypeMap](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L94)<br>L94–L98 | [MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | [詳細6 §7.3](#reference-section-7-3) |

### Smart.Data.Accessor.Shared/Helpers/NameConverter.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16)<br>L16–L23 | [AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[MethodResolver.Resolve](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L17)<br>[MethodResolver.ColumnName](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L244)<br>[ColumnAttributeHelper.Read](../Smart.Data.Accessor.Shared/Helpers/ColumnAttributeHelper.cs#L14) | [NameConverter.ConvertCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L25)<br>[NameConverter.ConvertSnakeCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L40) | [詳細6 §7.2](#reference-section-7-2) |
| [NameConverter.ConvertCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L25)<br>L25–L38 | [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | — | [詳細6 §7.2](#reference-section-7-2) |
| [NameConverter.ConvertSnakeCase](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L40)<br>L40–L79 | [NameConverter.Convert](../Smart.Data.Accessor.Shared/Helpers/NameConverter.cs#L16) | — | [詳細6 §7.2](#reference-section-7-2) |

### Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs

[処理の解説](#reference)。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13)<br>L13–L25 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[ClassScanner.ResolveClass](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L22)<br>[ClassScanner.EnumerateMethods](../Smart.Data.Accessor.Shared/Builders/ClassScanner.cs#L47) | [NamingAttributeHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L44) | [詳細6 §7.2](#reference-section-7-2) |
| [NamingAttributeHelper.FindInvalid](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L27)<br>L27–L42 | [AccessorModelBuilder.ReportInvalidNamingValue](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L299) | [NamingAttributeHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L44) | [詳細6 §7.2](#reference-section-7-2) |
| [NamingAttributeHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L44)<br>L44–L45 | [NamingAttributeHelper.Resolve](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L13)<br>[NamingAttributeHelper.FindInvalid](../Smart.Data.Accessor.Shared/Helpers/NamingAttributeHelper.cs#L27) | — | [詳細6 §7.2](#reference-section-7-2) |

### Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs

[処理の解説](#model)。Builderでの使い方は[Builderの章](#builders)も参照。

| 定義と行 | 直接の呼び出し元 | 直接の呼び出し先 | 解説 |
| --- | --- | --- | --- |
| [ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17)<br>L17–L119 | [AccessorModelBuilder.BuildPocoProperties](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2233)<br>[MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83)<br>[MethodResolver.ResolveColumn](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L153)<br>[ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140) | [EnumValueHelper.IsDefined](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L9)<br>[EnumValueHelper.ToText](../Smart.Data.Accessor.Shared/Helpers/EnumValueHelper.cs#L44)<br>[MappingAttributeHelper.TryGetTypeMap](../Smart.Data.Accessor.Shared/Helpers/MappingAttributeHelper.cs#L94)<br>[ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174)<br>[ValueBindingResolver.TryGetProviderDbType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L232)<br>[ValueBindingResolver.InferDbTypeExpression](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L269) | [詳細2 §5.1](#model-section-5-1) |
| [ValueBindingResolver.HasValueAttributes](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L121)<br>L121–L138 | [MethodResolver.ResolveValueParams](../Smart.Data.Accessor.Shared/Builders/MethodResolver.cs#L83) | [ConverterScopeHelper.TryGetHandlerConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L19) | [詳細5 §4.1](#builders-section-4-1) |
| [ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140)<br>L140–L172 | [AccessorModelBuilder.BuildAccessorModel](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L321)<br>[AccessorModelBuilder.BuildMemberBindings](../Smart.Data.Accessor.Generator/AccessorModelBuilder.cs#L2295) | [ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17)<br>[ValueBindingResolver.GetElementType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L201) | [詳細2 §5.1](#model-section-5-1) |
| [ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174)<br>L174–L199 | [ValueBindingDiagnostics.ResolveConverter](../Smart.Data.Accessor.Generator/ValueBindingDiagnostics.cs#L35)<br>[ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [ConverterScopeHelper.CollectHandlerConverters](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L40)<br>[ConverterScopeHelper.FindTypeKeyedConverter](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L53)<br>[ValueBindingResolver.Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206) | [詳細2 §8](#model-section-8) |
| [ValueBindingResolver.GetElementType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L201)<br>L201–L204 | [ValueBindingResolver.ResolveWithElement](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L140) | — | [詳細2 §5.1](#model-section-5-1) |
| [ValueBindingResolver.Validate](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L206)<br>L206–L230 | [ValueBindingResolver.ResolveConverter](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L174) | [ConverterScopeHelper.TryGetConverterTypes](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L68)<br>[ConverterScopeHelper.ClrMatchesValueType](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L91)<br>[ConverterScopeHelper.HasCallableConversionMethods](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L94) | [詳細2 §8](#model-section-8) |
| [ValueBindingResolver.TryGetProviderDbType](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L232)<br>L232–L267 | [ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | — | [詳細2 §5.1](#model-section-5-1) |
| [ValueBindingResolver.InferDbTypeExpression](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L269)<br>L269–L302 | [ValueBindingResolver.Resolve](../Smart.Data.Accessor.Shared/Helpers/ValueBindingResolver.cs#L17) | [ConverterScopeHelper.UnwrapNullable](../Smart.Data.Accessor.Shared/Helpers/ConverterScopeHelper.cs#L83) | [詳細2 §5.1](#model-section-5-1) |

### メソッドを持たないファイルの読み先

データ定義や診断Descriptorのファイルは、メソッド表だけでは現れない。以下もGeneratorの構成要素に含まれる。

| ファイル | 読み先 |
| --- | --- |
| [Smart.Data.Accessor.Generator/Builders/Models/CountModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/CountModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/DeleteModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/DeleteModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/InsertModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/InsertModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/SelectModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/SelectModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/SelectSingleModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/SelectSingleModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/StandardClassModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/StandardClassModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/StandardMethodModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/StandardMethodModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/TruncateModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/TruncateModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Builders/Models/UpdateModel.cs](../Smart.Data.Accessor.Generator/Builders/Models/UpdateModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Generator/Diagnostics.cs](../Smart.Data.Accessor.Generator/Diagnostics.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/AccessorModel.cs](../Smart.Data.Accessor.Generator/Models/AccessorModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/ColumnInfo.cs](../Smart.Data.Accessor.Generator/Models/ColumnInfo.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/ConverterReadBinding.cs](../Smart.Data.Accessor.Generator/Models/ConverterReadBinding.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/ImplicitBinding.cs](../Smart.Data.Accessor.Generator/Models/ImplicitBinding.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/InjectModel.cs](../Smart.Data.Accessor.Generator/Models/InjectModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/MemberBinding.cs](../Smart.Data.Accessor.Generator/Models/MemberBinding.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/MethodModel.cs](../Smart.Data.Accessor.Generator/Models/MethodModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/OptionModel.cs](../Smart.Data.Accessor.Generator/Models/OptionModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/OutputBinding.cs](../Smart.Data.Accessor.Generator/Models/OutputBinding.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/ParameterModel.cs](../Smart.Data.Accessor.Generator/Models/ParameterModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/PendingReference.cs](../Smart.Data.Accessor.Generator/Models/PendingReference.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/PocoBindProperty.cs](../Smart.Data.Accessor.Generator/Models/PocoBindProperty.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/RegistrationMethodModel.cs](../Smart.Data.Accessor.Generator/Models/RegistrationMethodModel.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Models/UsingDirective.cs](../Smart.Data.Accessor.Generator/Models/UsingDirective.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Generator/Sql/Nodes/NodeBase.cs](../Smart.Data.Accessor.Generator/Sql/Nodes/NodeBase.cs) | [データ構造・補助部品](#reference) / [該当処理](#sql) |
| [Smart.Data.Accessor.Generator/Sql/TokenType.cs](../Smart.Data.Accessor.Generator/Sql/TokenType.cs) | [データ構造・補助部品](#reference) / [該当処理](#sql) |
| [Smart.Data.Accessor.Shared/Builders/BuilderDiagnostics.cs](../Smart.Data.Accessor.Shared/Builders/BuilderDiagnostics.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Shared/Builders/ClassScan.cs](../Smart.Data.Accessor.Shared/Builders/ClassScan.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Shared/Builders/MethodResolution.cs](../Smart.Data.Accessor.Shared/Builders/MethodResolution.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Shared/Builders/ParameterPairing.cs](../Smart.Data.Accessor.Shared/Builders/ParameterPairing.cs) | [データ構造・補助部品](#reference) / [該当処理](#builders) |
| [Smart.Data.Accessor.Shared/Helpers/NamingConvention.cs](../Smart.Data.Accessor.Shared/Helpers/NamingConvention.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Shared/Helpers/ValueBindingInfo.cs](../Smart.Data.Accessor.Shared/Helpers/ValueBindingInfo.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
| [Smart.Data.Accessor.Shared/WellKnownTypeNames.cs](../Smart.Data.Accessor.Shared/WellKnownTypeNames.cs) | [データ構造・補助部品](#reference) / [該当処理](#reference) |
