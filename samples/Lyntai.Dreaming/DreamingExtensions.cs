using Lyntai.Dreaming;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Lyntai;

public static class DreamingExtensions
{
    /// <summary>Register the host's dream journal. No model calls or writes occur at registration.</summary>
    public static LyntaiBuilder AddDreaming(this LyntaiBuilder builder, DreamSourcePolicy? policy = null)
    {
        builder.Services.TryAddSingleton(policy ?? new DreamSourcePolicy());
        builder.Services.TryAddSingleton<DreamJournal>();
        return builder;
    }
}
