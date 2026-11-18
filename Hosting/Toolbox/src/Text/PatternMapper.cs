using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Text;

public class PatternMapper
{
    public readonly Regex pattern;
    public readonly Func<string, string?>? mapper;
    private readonly Func<string, CancellationToken, Task<string?>>? asyncMapper;

    public bool IsAsync => asyncMapper != null;

    public PatternMapper(Regex pattern, Func<string, string?> mapper)
    {
        ValidatePattern(pattern);
        this.pattern = pattern;
        this.mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    public PatternMapper(Regex pattern, Func<string, CancellationToken, Task<string?>> mapper)
    {
        ValidatePattern(pattern);
        this.pattern = pattern;
        asyncMapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    private static void ValidatePattern(Regex pattern)
    {
        if ((pattern.GetGroupNumbers().Length - 1) != 1)
            throw new ArgumentException($"{nameof(pattern)} should contain one and only one matching group");
    }

    public string Map(string input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        if (mapper != null)
        {
            return pattern.Replace(input, match =>
            {
                string variableName = match.Groups[1].Value;
                string? configValue = mapper(variableName);
                return configValue ?? match.Value;
            });
        }
        else
            return MapAsync(input, cancellationToken).GetAwaiter().GetResult();
    }

    public async Task<string> MapAsync(string input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        cancellationToken.ThrowIfCancellationRequested();

        if (asyncMapper != null)
        {
            var matches = pattern.Matches(input);
            if (matches.Count == 0)
                return input;

            var tasks = matches.Cast<Match>().Select(async match =>
            {
                string variableName = match.Groups[1].Value;
                string? value = await asyncMapper(variableName, cancellationToken);
                return (Match: match, Replacement: value ?? match.Value);
            });

            var results = await Task.WhenAll(tasks).WaitAsync(cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            var sb = new StringBuilder();
            int lastIndex = 0;

            foreach (var item in results)
            {
                sb.Append(input, lastIndex, item.Match.Index - lastIndex);
                sb.Append(item.Replacement);
                lastIndex = item.Match.Index + item.Match.Length;
            }

            sb.Append(input, lastIndex, input.Length - lastIndex);

            return sb.ToString();
        }
        else
        {
            // Si le mapper est synchrone, on délégue simplement à la méthode Map
            return await Task.Run(() => Map(input, cancellationToken), cancellationToken);
        }
    }
}