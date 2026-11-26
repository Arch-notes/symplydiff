// .NET Framework 4.8 互換のためのシム。
// 参照先 SymplyDiff.Core の record / init-only プロパティを使う側でも
// コンパイラが System.Runtime.CompilerServices.IsExternalInit を求めるため、
// ここで定義しておく。（ランタイムの動作には影響しない。NuGet 依存でもない。）
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
