using GarminMediaSync.Core.Models;

namespace GarminMediaSync.Core.LocalLibrary;

/// <summary>Reads tag metadata from an audio file.</summary>
public interface IMetadataReader
{
    Task<AudioMetadata> ReadAsync(string filePath, CancellationToken cancellationToken = default);
}
