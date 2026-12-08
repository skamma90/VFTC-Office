using System.IO.Compression;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace VftcDailyReport.MongoMigrator;

/// <summary>Where the old documents come from: a running MongoDB, or a mongodump archive file.</summary>
public interface IDocumentSource
{
    string Describe();
    Task<IReadOnlyCollection<string>> CollectionNamesAsync();
    IAsyncEnumerable<BsonDocument> ReadAsync(string collection);
}

public sealed class MongoSource(IMongoDatabase db) : IDocumentSource
{
    public string Describe() => $"MongoDB database '{db.DatabaseNamespace.DatabaseName}'";

    public async Task<IReadOnlyCollection<string>> CollectionNamesAsync() =>
        await (await db.ListCollectionNamesAsync()).ToListAsync();

    public async IAsyncEnumerable<BsonDocument> ReadAsync(string collection)
    {
        using var cursor = await db.GetCollection<BsonDocument>(collection)
            .Find(FilterDefinition<BsonDocument>.Empty).SortBy(d => d["_id"]).ToCursorAsync();
        while (await cursor.MoveNextAsync())
            foreach (var doc in cursor.Current) yield return doc;
    }
}

/// <summary>
/// Reads a <c>mongodump --archive</c> file (gzipped or not) without a MongoDB server. The format: a magic number,
/// a header document, one metadata document per collection, a terminator; then blocks of documents, each block
/// introduced by a namespace header {db, collection, EOF} and ended by a terminator.
/// </summary>
public sealed class ArchiveSource : IDocumentSource
{
    private const uint Magic = 0x8199e26d;
    private const int Terminator = -1;

    private readonly string _path;
    private readonly string _database;
    private readonly Dictionary<string, List<BsonDocument>> _collections = new(StringComparer.OrdinalIgnoreCase);

    public ArchiveSource(string path, string? database)
    {
        _path = path;
        var all = Load(path);
        // The app's database: the one asked for, else the only one besides MongoDB's own, else Mongoose's "test".
        var appDbs = all.Keys.Select(k => k.Db).Distinct().Where(d => d is not ("admin" or "local" or "config")).ToList();
        _database = database ?? (appDbs.Count == 1 ? appDbs[0] : "test");
        foreach (var ((db, collection), docs) in all)
            if (db == _database) _collections[collection] = docs;
        if (_collections.Count == 0)
            throw new InvalidOperationException($"The archive has no database '{_database}'. It has: {string.Join(", ", appDbs)}.");
    }

    public string Describe() => $"archive {Path.GetFileName(_path)}, database '{_database}'";

    public Task<IReadOnlyCollection<string>> CollectionNamesAsync() =>
        Task.FromResult<IReadOnlyCollection<string>>(_collections.Keys.ToList());

    public async IAsyncEnumerable<BsonDocument> ReadAsync(string collection)
    {
        await Task.CompletedTask;
        foreach (var doc in _collections.GetValueOrDefault(collection) ?? []) yield return doc;
    }

    private static Dictionary<(string Db, string Collection), List<BsonDocument>> Load(string path)
    {
        using var file = File.OpenRead(path);
        var gzip = file.ReadByte() == 0x1f && file.ReadByte() == 0x8b;
        file.Position = 0;
        using var raw = gzip ? new GZipStream(file, CompressionMode.Decompress) : (Stream)file;
        using var buffered = new BufferedStream(raw);
        using var reader = new BinaryReader(buffered);

        if (reader.ReadUInt32() != Magic) throw new InvalidDataException("Not a mongodump archive (wrong magic number).");
        ReadDocument(reader, out _);                                   // archive header
        var result = new Dictionary<(string, string), List<BsonDocument>>();
        while (ReadDocument(reader, out var meta))                     // one per collection, until the terminator
            result.TryAdd((meta!["db"].AsString, meta["collection"].AsString), []);

        while (ReadDocument(reader, out var header, allowEnd: true))   // namespace blocks
        {
            var key = (header!["db"].AsString, header["collection"].AsString);
            if (!result.TryGetValue(key, out var docs)) result[key] = docs = [];
            while (ReadDocument(reader, out var doc)) docs.Add(doc!);
        }
        return result;
    }

    /// <summary>Reads one BSON document; false at a terminator (or, with <paramref name="allowEnd"/>, at the end).</summary>
    private static bool ReadDocument(BinaryReader reader, out BsonDocument? doc, bool allowEnd = false)
    {
        doc = null;
        var lengthBytes = reader.ReadBytes(4);
        if (lengthBytes.Length == 0 && allowEnd) return false;
        if (lengthBytes.Length < 4) throw new InvalidDataException("The archive ends in the middle of a document.");
        var length = BitConverter.ToInt32(lengthBytes);
        if (length == Terminator) return false;
        if (length < 5) throw new InvalidDataException($"Bad document length {length} in the archive.");
        var rest = reader.ReadBytes(length - 4);   // loops until it has them all (gzip streams return short reads)
        if (rest.Length != length - 4) throw new InvalidDataException("The archive ends in the middle of a document.");
        var bytes = new byte[length];
        lengthBytes.CopyTo(bytes, 0);
        rest.CopyTo(bytes, 4);
        doc = BsonSerializer.Deserialize<BsonDocument>(bytes);
        return true;
    }
}
