using System.Globalization;

namespace Ocs.Core;

public static class Loc
{
    public static bool English { get; set; } = true;

    public static string T(string ru, string en) => English ? en : ru;
}
