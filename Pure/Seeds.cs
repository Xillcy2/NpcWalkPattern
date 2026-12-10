namespace NpcWalkPattern.Pure;

/// <summary>The lasting seed (design 6.2): FNV-1a 64 over UTF-16 code units, fields separated by a 0 unit. Never string.GetHashCode.</summary>
public static class Seeds
{
    public static ulong Of(string templateId, string leaderRecordId, string leaderName)
    {
        ulong h = 0xCBF29CE484222325UL;
        string[] fields = [templateId, leaderRecordId, leaderName];
        for (int k = 0; k < fields.Length; k++)
        {
            if (k > 0) h *= 0x100000001B3UL;          // separator: a 0 code unit (h ^ 0 == h)
            foreach (char ch in fields[k]) h = (h ^ ch) * 0x100000001B3UL;
        }
        return h;
    }
}
