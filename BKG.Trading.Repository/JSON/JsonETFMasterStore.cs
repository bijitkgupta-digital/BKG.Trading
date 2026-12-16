using BKG.Trading.Applications.Contracts;
using BKG.Trading.Domain.Entity;
using System.Text.Json;

namespace BKG.Trading.Repository.JSON;

public sealed class JsonETFMasterStore : ITradingRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;

    public JsonETFMasterStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public async Task<IReadOnlyList<ETF>> LoadETFMasterAsync(CancellationToken cancellationToken = default)
    {
        await using FileStream fileStream = File.OpenRead(_filePath);
        List<ETF>? etfs = await JsonSerializer.DeserializeAsync<List<ETF>>(
            fileStream,
            SerializerOptions,
            cancellationToken);

        if (etfs is null || etfs.Count == 0)
        {
            throw new InvalidDataException($"{Path.GetFileName(_filePath)} must contain at least one ETF entry.");
        }

        HashSet<string> symbols = new(StringComparer.OrdinalIgnoreCase);
        foreach (ETF etf in etfs)
        {
            Validate(etf);
            if (!symbols.Add(etf.ETFName))
            {
                throw new InvalidDataException($"{Path.GetFileName(_filePath)} contains duplicate ETF '{etf.ETFName}'.");
            }
        }

        return etfs;
    }

    public async Task SaveETFMasterAsync(IReadOnlyCollection<ETF> etfs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(etfs);
        string temporaryFilePath = $"{_filePath}.tmp";

        await using (FileStream fileStream = File.Create(temporaryFilePath))
        {
            await JsonSerializer.SerializeAsync(fileStream, etfs, SerializerOptions, cancellationToken);
        }

        File.Move(temporaryFilePath, _filePath, overwrite: true);
    }

    private static void Validate(ETF etf)
    {
        if (string.IsNullOrWhiteSpace(etf.ETFName) || etf.ATH <= 0)
        {
            throw new InvalidDataException("Each ETF master entry requires ETFName and an ATH greater than zero.");
        }

        if (etf.Level1 <= 0
            || etf.Level2 < etf.Level1
            || etf.Level3 < etf.Level2
            || etf.Level4 < etf.Level3)
        {
            throw new InvalidDataException($"ETF level thresholds are invalid for '{etf.ETFName}'.");
        }
    }
}
