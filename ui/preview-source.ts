import type {Preview} from './model';

// Pair immutable frame identity with the one DOM image that currently owns it.
// Comparing full data URLs per face otherwise copies several megabytes per chip.
export const displayedPreview=new WeakMap<Preview,HTMLImageElement>();
