using System.Runtime.CompilerServices;

namespace Type2Voice.Core;

public interface ITextTranslator
{
    Task<string> TranslateAsync(SpeechRequest request, CancellationToken cancellationToken);
}

public sealed class TranslationException(string message) : Exception(message);

public sealed class TranslatingTtsProvider : ITtsProvider
{
    private readonly ITtsProvider tts;
    private readonly ITextTranslator translator;
    public TranslatingTtsProvider(ITtsProvider tts, ITextTranslator translator) { this.tts = tts; this.translator = translator; }
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        request.Validate(); cancellationToken.ThrowIfCancellationRequested();
        var synthesis = request;
        if (request.Language != "Chinese")
        {
            if (request.Language is not ("Japanese" or "English")) throw new TranslationException("仅支持中文、日文和英文输出。");
            var text = await translator.TranslateAsync(request, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 10000) throw new TranslationException("译文为空或过长，请缩短输入后重试。");
            synthesis = request with { Text = text };
        }
        await foreach (var chunk in tts.SynthesizeAsync(synthesis, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested(); yield return chunk;
        }
    }
}
