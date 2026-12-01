namespace KeelMatrix.Ucum;

internal static class CodeLimits
{
    internal static UcumErrorCode? Check(string code)
    {
        if (code.Length == 0) return UcumErrorCode.InvalidCode;
        if (code.IndexOf('{') >= 0 || code.IndexOf('}') >= 0) return UcumErrorCode.UnsupportedAnnotations;
        if (code.Length > 256) return UcumErrorCode.CodeLimitExceeded;
        bool bracket = false;
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c < '!' || c > '~') return UcumErrorCode.InvalidCode;
            if (c == '[')
            {
                if (bracket) return UcumErrorCode.InvalidCode;
                bracket = true;
            }
            else if (c == ']')
            {
                if (!bracket) return UcumErrorCode.InvalidCode;
                bracket = false;
            }
            else if (!bracket)
            {
                if (c == '(' && ++depth > 10) return UcumErrorCode.CodeLimitExceeded;
                if (c == ')' && --depth < 0) return UcumErrorCode.InvalidCode;
                if (c >= '0' && c <= '9')
                {
                    int start = i;
                    int magnitude = c - '0';
                    while (i + 1 < code.Length && code[i + 1] is >= '0' and <= '9')
                        magnitude = Math.Min(31, magnitude * 10 + code[++i] - '0');
                    int previous = start - 1;
                    if (previous >= 0 && code[previous] is '+' or '-') previous--;
                    bool factor = previous < 0 || code[previous] is '.' or '/' or '(';
                    if (factor && magnitude == 0) return UcumErrorCode.InvalidCode;
                    if (!factor && magnitude > 30)
                        return UcumErrorCode.CodeLimitExceeded;
                }
            }
        }
        return bracket || depth != 0 ? UcumErrorCode.InvalidCode : null;
    }
}
