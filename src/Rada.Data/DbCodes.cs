using System.Text;

namespace Rada.Data;

/// <summary>How names are stored: in snake_case, for enums the same as in the model's JSON.</summary>
public static class DbCodes
{
    /// <summary>BasisAndWhole → basis_and_whole, OtherBill → other_bill.</summary>
    public static string Of<T>(T value) where T : struct, Enum => SnakeCase(value.ToString());

    /// <summary>VoteEventId → vote_event_id, Sha256 → sha256.</summary>
    public static string SnakeCase(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }
}
