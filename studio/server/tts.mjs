// Synteza mowy z czasami słów (do napisów i ruchu ust).
// voice: {provider: "Azure"|"ElevenLabs", voiceId, rate, pitch, model, extra:{...}}
// credentials: {azureKey, azureRegion, elevenLabsKey}
// Zwraca {audio: Buffer (mp3), words: [{text,startMs,endMs}], durationMs}

const PERMISSIONS = {
  text_to_speech: "Text to Speech",
  voices_read: "Voices: Read",
  sound_generation: "Sound Effects",
  music_generation: "Music Generation",
  forced_alignment: "Forced Alignment",
};

/** Czytelny komunikat zamiast surowej odpowiedzi ElevenLabs (np. brak uprawnienia klucza). */
export function elevenLabsError(status, body) {
  if (body.includes("api_key_id_used_as_api_key"))
    return "W Studiu jest zapisany identyfikator klucza ElevenLabs zamiast samego klucza (prawdziwy zaczyna się od sk_).";
  const missing = /missing the permission (\w+)/.exec(body)?.[1];
  if (missing)
    return `Klucz ElevenLabs nie ma uprawnienia „${PERMISSIONS[missing] ?? missing}”. Włącz je w ElevenLabs → Developers → API Keys → edycja klucza (dla Studia: Text to Speech, Voices: Read, Sound Effects, Music Generation, Forced Alignment).`;
  if (status === 401) return "ElevenLabs odrzucił klucz — sprawdź, czy jest aktualny (Studio reklam → Głos i dźwięk).";
  if (status === 429) return "ElevenLabs: wyczerpany limit znaków albo za dużo zapytań naraz — sprawdź plan konta.";
  return `ElevenLabs ${status}: ${body.slice(0, 200)}`;
}

const xml = (s) => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");

export async function synthesize(voice, credentials, text) {
  if (!text?.trim()) throw Object.assign(new Error("Pusty tekst sceny"), { status: 400 });
  const provider = String(voice?.provider ?? "Azure").toLowerCase();
  if (provider === "azure") return azure(voice, credentials, text);
  if (provider === "elevenlabs") return elevenLabs(voice, credentials, text);
  throw Object.assign(new Error(`Nieznany dostawca głosu: ${voice?.provider}`), { status: 400 });
}

async function azure(voice, { azureKey, azureRegion } = {}, text) {
  if (!azureKey || !azureRegion) throw Object.assign(new Error("Brak klucza lub regionu Azure Speech (Ustawienia → Głos)"), { status: 400 });
  const sdk = (await import("microsoft-cognitiveservices-speech-sdk")).default;
  const cfg = sdk.SpeechConfig.fromSubscription(azureKey, azureRegion);
  cfg.speechSynthesisOutputFormat = sdk.SpeechSynthesisOutputFormat.Audio24Khz96KBitRateMonoMp3;
  const synth = new sdk.SpeechSynthesizer(cfg, null);
  const words = [];
  synth.wordBoundary = (_, e) => {
    if (e.boundaryType !== sdk.SpeechSynthesisBoundaryType.Word) return;
    words.push({
      text: e.text,
      startMs: Math.round(e.audioOffset / 10000),
      endMs: Math.round((e.audioOffset + e.duration) / 10000),
    });
  };
  const ssml = `<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" xml:lang="pl-PL">
<voice name="${xml(voice.voiceId)}"><prosody rate="${xml(voice.rate || "+0%")}" pitch="${xml(voice.pitch || "+0Hz")}">${xml(text)}</prosody></voice></speak>`;
  try {
    const result = await new Promise((res, rej) => synth.speakSsmlAsync(ssml, res, rej));
    if (result.reason !== sdk.ResultReason.SynthesizingAudioCompleted)
      throw new Error(`Azure TTS: ${result.errorDetails ?? result.reason}`);
    return { audio: Buffer.from(result.audioData), words, durationMs: Math.round(result.audioDuration / 10000) };
  } finally {
    synth.close();
  }
}

/** Modele z tagami emocji w nawiasach kwadratowych ([excited], [whispers]…): Eleven v3 i v4. */
export const expressiveModel = (model) => /^eleven_v[34]/i.test(String(model ?? ""));

/** Tekst bez tagów audio — do wyrównania słów i napisów (tagi nie są wypowiadane). */
export const stripTags = (text) => String(text ?? "").replace(/\[[^\]]{1,40}\]/g, " ").replace(/\s{2,}/g, " ").trim();

/**
 * Słowa z wyrównania znakowego ElevenLabs. Tagi audio ([excited]) i ich zawartość są pomijane — nie trafiają do napisów.
 * a = {characters[], character_start_times_seconds[], character_end_times_seconds[]}
 */
export function wordsFromAlignment(a) {
  const words = [];
  let cur = null, inTag = false;
  a?.characters?.forEach((ch, i) => {
    if (ch === "[") { inTag = true; if (cur) { words.push(cur); cur = null; } return; }
    if (inTag) { if (ch === "]") inTag = false; return; }
    if (/[\p{L}\p{N}'’-]/u.test(ch)) {
      if (!cur) cur = { text: "", startMs: Math.round(a.character_start_times_seconds[i] * 1000), endMs: 0 };
      cur.text += ch;
      cur.endMs = Math.round(a.character_end_times_seconds[i] * 1000);
    } else if (cur) {
      words.push(cur);
      cur = null;
    }
  });
  if (cur) words.push(cur);
  return words;
}

/** Ustawienia głosu dla modelu: v3 przyjmuje tylko stabilność 0 / 0,5 / 1 (kreatywny / naturalny / stabilny). */
export function voiceSettingsFor(model, extra = {}, rate) {
  const speed = Number.parseFloat(rate);
  const withSpeed = Number.isFinite(speed) && speed > 0.6 && speed < 1.3 ? { speed } : {};
  const stability = Number(extra.stability ?? 0.5);
  if (/^eleven_v3/i.test(model)) {
    const snapped = stability < 0.25 ? 0 : stability < 0.75 ? 0.5 : 1;
    return { stability: snapped, ...withSpeed };
  }
  return {
    stability,
    similarity_boost: extra.similarity_boost ?? 0.75,
    style: extra.style ?? 0.15,
    use_speaker_boost: true,
    ...withSpeed,
  };
}

const BITRATE = 128; // mp3_44100_128 (CBR) — długość liczymy z rozmiaru pliku

async function elevenLabs(voice, { elevenLabsKey } = {}, text) {
  if (!elevenLabsKey) throw Object.assign(new Error("Brak klucza ElevenLabs (Ustawienia → Głos)"), { status: 400 });
  const model = voice.model || "eleven_multilingual_v2";
  // Modele bez tagów nie mogą przeczytać „[excited]” na głos.
  const spoken = expressiveModel(model) ? String(text) : stripTags(text);
  const headers = { "xi-api-key": elevenLabsKey, "content-type": "application/json" };
  const voicePath = `https://api.elevenlabs.io/v1/text-to-speech/${encodeURIComponent(voice.voiceId)}`;

  // Kolejne próby: pełne ustawienia → bez ustawień głosu → bez kodu języka (nowe modele bywają wybredne co do pól).
  const bodies = [
    { text: spoken, model_id: model, language_code: "pl", voice_settings: voiceSettingsFor(model, voice.extra ?? {}, voice.rate) },
    { text: spoken, model_id: model, language_code: "pl" },
    { text: spoken, model_id: model },
  ];
  const retryable = (status, body) => (status === 400 || status === 422) && !/api_key|quota|credits|voice_not_found/i.test(body);

  // 1) Mowa ze znacznikami czasu.
  let lastError = null;
  for (const body of bodies) {
    const res = await fetch(`${voicePath}/with-timestamps?output_format=mp3_44100_${BITRATE}`, { method: "POST", headers, body: JSON.stringify(body) });
    if (res.ok) {
      const data = await res.json();
      const audio = Buffer.from(data.audio_base64, "base64");
      const words = wordsFromAlignment(data.alignment ?? data.normalized_alignment);
      if (words.length > 0) return { audio, words, durationMs: Math.round((audio.length * 8) / BITRATE) };
      // Brak wyrównania (model go nie oddaje) — dopasujemy słowa niżej.
      return { audio, words: await align(elevenLabsKey, audio, stripTags(text)), durationMs: Math.round((audio.length * 8) / BITRATE) };
    }
    const errText = await res.text();
    lastError = { status: res.status, body: errText };
    if (res.status === 401 || res.status === 429 || !retryable(res.status, errText)) break;
  }
  if (lastError && (lastError.status === 401 || lastError.status === 429 || /api_key|permission/i.test(lastError.body)))
    throw Object.assign(new Error(elevenLabsError(lastError.status, lastError.body)), { status: 400 });

  // 2) Model bez „with-timestamps”: zwykła synteza + wyrównanie wymuszone (Forced Alignment).
  for (const body of bodies) {
    const res = await fetch(`${voicePath}?output_format=mp3_44100_${BITRATE}`, { method: "POST", headers, body: JSON.stringify(body) });
    if (res.ok) {
      const audio = Buffer.from(await res.arrayBuffer());
      return { audio, words: await align(elevenLabsKey, audio, stripTags(text)), durationMs: Math.round((audio.length * 8) / BITRATE) };
    }
    const errText = await res.text();
    lastError = { status: res.status, body: errText };
    if (!retryable(res.status, errText)) break;
  }
  throw Object.assign(new Error(elevenLabsError(lastError?.status ?? 500, lastError?.body ?? "")), { status: 400 });
}

/** ElevenLabs Forced Alignment: czasy słów dla gotowego nagrania i tekstu (bez tagów). */
export async function align(key, audio, text) {
  const form = new FormData();
  form.append("file", new Blob([audio], { type: "audio/mpeg" }), "speech.mp3");
  form.append("text", text);
  const res = await fetch("https://api.elevenlabs.io/v1/forced-alignment", { method: "POST", headers: { "xi-api-key": key }, body: form });
  if (!res.ok) {
    const body = await res.text();
    throw Object.assign(new Error("Dopasowanie napisów do głosu: " + elevenLabsError(res.status, body)), { status: 400 });
  }
  return wordsFromForcedAlignment(await res.json());
}

/** Odpowiedź Forced Alignment → słowa w ms (bez spacji i interpunkcji jako osobnych „słów”). */
export function wordsFromForcedAlignment(data) {
  return (data?.words ?? [])
    .map((w) => ({ text: String(w.text ?? "").replace(/[^\p{L}\p{N}'’-]/gu, ""), startMs: Math.round(Number(w.start) * 1000), endMs: Math.round(Number(w.end) * 1000) }))
    .filter((w) => w.text.length > 0 && Number.isFinite(w.startMs) && Number.isFinite(w.endMs));
}

/** Słownik wymowy: lektor mówi „ej-aj”, a napis pokazuje „AI” (klucze małymi literami). */
export const displayWords = (words, display) => {
  if (!display || typeof display !== "object") return words;
  return words.map((w) => {
    const shown = display[String(w.text).toLowerCase()];
    return typeof shown === "string" && shown.length > 0 ? { ...w, text: shown } : w;
  });
};
