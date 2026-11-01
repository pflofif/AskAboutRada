using System.Text;

namespace Rada.Data;

/// <summary>How enums are stored: their names in snake_case, the same as in the model's JSON.</summary>
public static class DbCodes
{
    /// <summary>BasisAndWhole → basis_and_whole, OtherBill → other_bill.</summary>
    public static string Of<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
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
