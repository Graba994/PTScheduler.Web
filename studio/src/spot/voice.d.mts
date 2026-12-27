export type VoiceWord = { text: string; startMs: number; endMs: number };
export type VoiceTake = { durationMs: number; words?: VoiceWord[] };
export type VoiceLine = { at: number; text: string };
export type Placed = { from: number; frames: number; rate: number; skip: number };
export const FPS: number, GAP: number, SLACK: number, MAX_RATE: number, TAIL: number, DUCK: number;
export const FITS: { rate: number; slack: number }[];
export function placeVoice(lines: VoiceLine[], takes: VoiceTake[], total: number): Placed[];
export function musicGain(frame: number, placed: Placed[]): number;
