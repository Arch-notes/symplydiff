// .NET Framework 4.8 互換のためのシム。
// record / init-only プロパティはコンパイラ機能で、LangVersion latest なら
// net48 向けでもコンパイルできる。ただしコンパイラは
// System.Runtime.CompilerServices.IsExternalInit という型を
// コンパイル対象アセンブリ内に求めるため、ここで定義しておく。
// （ランタイムの動作には影響しない。NuGet 依存でもない。）
// なお Math.Clamp は使わず、呼び出し側で Math.Min/Math.Max に置き換えた。
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
