using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Text;

public class PatternMapper
{
    private readonly Regex pattern;
    private readonly Func<string, string?>? mapper;
    private readonly Func<string, CancellationToken, Task<string?>>? asyncMapper;

    public bool IsAsync => asyncMapper != null;

    public PatternMapper(Regex pattern, Func<string, string?> mapper)
    {
        this.pattern = ValidatePattern(pattern);
        this.mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    public PatternMapper(Regex pattern, Func<string, CancellationToken, Task<string?>> mapper)
    {
        this.pattern = ValidatePattern(pattern);
        asyncMapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
    }

    private static Regex ValidatePattern(Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        if ((pattern.GetGroupNumbers().Length - 1) != 1)
            throw new ArgumentException("The pattern should contain one and only one capturing group.", nameof(pattern));

        return pattern;
    }

    public string Map(string input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        cancellationToken.ThrowIfCancellationRequested();

        if (mapper != null)
        {
            return pattern.Replace(input, match =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                string variableName = match.Groups[1].Value;
                string? configValue = mapper(variableName);
                return configValue ?? match.Value;
            });
        }
        else
            return Task.Run(() => MapAsync(input, cancellationToken), cancellationToken).GetAwaiter().GetResult();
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

            var tasks = matches.Select(async match =>
            {
                string variableName = match.Groups[1].Value;
                string? value = await asyncMapper(variableName, cancellationToken).ConfigureAwait(false);
                return (Match: match, Replacement: value ?? match.Value);
            });

            var results = await Task.WhenAll(tasks).WaitAsync(cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            var sb = new StringBuilder(input.Length);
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
            return Map(input, cancellationToken);
        }
    }
}
