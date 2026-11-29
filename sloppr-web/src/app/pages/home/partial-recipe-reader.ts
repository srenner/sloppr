export interface PartialRecipeIngredient {
  name?: string;
  quantity?: string;
  unit?: string;
  group?: string;
  note?: string;
  label: string;
}

export interface PartialRecipeStep {
  instruction?: string;
  group?: string;
}

export interface PartialRecipe {
  name?: string;
  description?: string;
  servingCount?: string;
  prepTimeMinutes?: string;
  cookTimeMinutes?: string;
  difficulty?: string;
  notes?: string;
  ingredients: PartialRecipeIngredient[];
  steps: PartialRecipeStep[];
}

/**
 * Accumulates the recipe JSON that the model streams and exposes whatever has been
 * decoded so far. The full object only becomes valid on the last token, so every
 * snapshot is a best-effort view used for display until the `done` event arrives.
 */
export class PartialRecipeReader {
  private buffer = '';

  push(chunk: string): PartialRecipe {
    this.buffer += chunk;
    return this.snapshot();
  }

  snapshot(): PartialRecipe {
    return toPartialRecipe(new JsonScanner(this.buffer).scan());
  }

  reset(): void {
    this.buffer = '';
  }
}

interface ScanResult<T> {
  value: T | undefined;
  complete: boolean;
}

class JsonScanner {
  private index = 0;

  constructor(private readonly text: string) {}

  scan(): unknown {
    return this.value().value;
  }

  private value(): ScanResult<unknown> {
    this.skipWhitespace();
    if (this.index >= this.text.length) {
      return { value: undefined, complete: false };
    }

    switch (this.text[this.index]) {
      case '{':
        return this.object();
      case '[':
        return this.array();
      case '"': {
        const result = this.string();
        return { value: result.value, complete: result.complete };
      }
      case 't':
        return this.literal('true', true);
      case 'f':
        return this.literal('false', false);
      case 'n':
        return this.literal('null', null);
      default:
        return this.number();
    }
  }

  private object(): ScanResult<Record<string, unknown>> {
    const result: Record<string, unknown> = {};
    this.index++;

    for (;;) {
      this.skipWhitespace();
      if (this.index >= this.text.length) {
        return { value: result, complete: false };
      }
      if (this.text[this.index] === '}') {
        this.index++;
        return { value: result, complete: true };
      }

      const key = this.string();
      if (!key.complete || key.value === undefined) {
        return { value: result, complete: false };
      }

      this.skipWhitespace();
      if (this.index >= this.text.length || this.text[this.index] !== ':') {
        return { value: result, complete: false };
      }
      this.index++;

      const value = this.value();
      if (value.value !== undefined) {
        result[key.value] = value.value;
      }
      if (!value.complete) {
        return { value: result, complete: false };
      }

      this.skipWhitespace();
      if (this.index >= this.text.length) {
        return { value: result, complete: false };
      }
      if (this.text[this.index] === ',') {
        this.index++;
        continue;
      }
      if (this.text[this.index] === '}') {
        this.index++;
        return { value: result, complete: true };
      }

      return { value: result, complete: false };
    }
  }

  private array(): ScanResult<unknown[]> {
    const result: unknown[] = [];
    this.index++;

    for (;;) {
      this.skipWhitespace();
      if (this.index >= this.text.length) {
        return { value: result, complete: false };
      }
      if (this.text[this.index] === ']') {
        this.index++;
        return { value: result, complete: true };
      }

      const value = this.value();
      if (value.value !== undefined) {
        result.push(value.value);
      }
      if (!value.complete) {
        return { value: result, complete: false };
      }

      this.skipWhitespace();
      if (this.index >= this.text.length) {
        return { value: result, complete: false };
      }
      if (this.text[this.index] === ',') {
        this.index++;
        continue;
      }
      if (this.text[this.index] === ']') {
        this.index++;
        return { value: result, complete: true };
      }

      return { value: result, complete: false };
    }
  }

  private string(): ScanResult<string> {
    if (this.text[this.index] !== '"') {
      return { value: undefined, complete: false };
    }

    this.index++;
    let result = '';

    while (this.index < this.text.length) {
      const char = this.text[this.index];

      if (char === '"') {
        this.index++;
        return { value: result, complete: true };
      }

      if (char === '\\') {
        if (this.index + 1 >= this.text.length) {
          return { value: result, complete: false };
        }

        const escaped = this.text[this.index + 1];
        if (escaped === 'u') {
          const hex = this.text.slice(this.index + 2, this.index + 6);
          if (hex.length < 4) {
            return { value: result, complete: false };
          }
          result += String.fromCharCode(Number.parseInt(hex, 16));
          this.index += 6;
          continue;
        }

        const decoded = decodeEscape(escaped);
        if (decoded === undefined) {
          return { value: result, complete: false };
        }
        result += decoded;
        this.index += 2;
        continue;
      }

      result += char;
      this.index++;
    }

    return { value: result, complete: false };
  }

  private number(): ScanResult<string> {
    const match = /^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?/.exec(this.text.slice(this.index));
    if (!match) {
      return { value: undefined, complete: false };
    }

    this.index += match[0].length;

    // A number is only safe to show once a delimiter follows; otherwise the next
    // chunk could still add digits.
    if (this.index >= this.text.length) {
      return { value: undefined, complete: false };
    }

    return { value: match[0], complete: true };
  }

  private literal(text: string, value: unknown): ScanResult<unknown> {
    const candidate = this.text.slice(this.index, this.index + text.length);
    if (candidate !== text || this.index + text.length > this.text.length) {
      return { value: undefined, complete: false };
    }

    this.index += text.length;
    return { value, complete: true };
  }

  private skipWhitespace(): void {
    while (
      this.index < this.text.length &&
      (this.text[this.index] === ' ' ||
        this.text[this.index] === '\n' ||
        this.text[this.index] === '\r' ||
        this.text[this.index] === '\t')
    ) {
      this.index++;
    }
  }
}

function decodeEscape(char: string): string | undefined {
  switch (char) {
    case '"':
      return '"';
    case '\\':
      return '\\';
    case '/':
      return '/';
    case 'b':
      return '\b';
    case 'f':
      return '\f';
    case 'n':
      return '\n';
    case 'r':
      return '\r';
    case 't':
      return '\t';
    default:
      return undefined;
  }
}

function toPartialRecipe(raw: unknown): PartialRecipe {
  const source = isRecord(raw) ? raw : {};

  return {
    name: asString(source['name']),
    description: asString(source['description']),
    servingCount: asString(source['servingCount']),
    prepTimeMinutes: asString(source['prepTimeMinutes']),
    cookTimeMinutes: asString(source['cookTimeMinutes']),
    difficulty: asString(source['difficulty']),
    notes: asString(source['notes']),
    // Steps and ingredients arrive as soon as their `{` does. Skip entries that
    // have no visible text yet so the streamed view never shows blank lines.
    // Ingredients also wait for their name: an amount like "1 cup" on its own is
    // not a useful ingredient line.
    ingredients: asArray(firstValue(source, ['ingredients', 'items']))
      .map(toPartialIngredient)
      .filter((ingredient) => !!ingredient.name?.trim()),
    steps: asArray(
      firstValue(source, [
        'steps',
        'step',
        'instructions',
        'directions',
        'method',
        'procedure',
        'recipeSteps',
        'cookingSteps',
      ]),
    )
      .map(toPartialStep)
      .filter((step) => !!step.instruction?.trim()),
  };
}

function toPartialIngredient(raw: unknown): PartialRecipeIngredient {
  if (typeof raw === 'string') {
    return { name: raw, label: raw };
  }

  const source = isRecord(raw) ? raw : {};
  const ingredient: PartialRecipeIngredient = {
    name: asString(source['name']),
    quantity: asString(source['quantity']),
    unit: asString(source['unit']),
    group: asString(source['group']),
    note: asString(source['note']),
    label: '',
  };

  if (!ingredient.name?.trim() && ingredient.note?.trim()) {
    ingredient.name = ingredient.note.trim();
    ingredient.note = undefined;
  }

  ingredient.label = [ingredient.quantity, ingredient.unit, ingredient.name]
    .filter((part): part is string => !!part)
    .join(' ');

  return ingredient;
}

function toPartialStep(raw: unknown): PartialRecipeStep {
  if (typeof raw === 'string') {
    return { instruction: raw };
  }

  const source = isRecord(raw) ? raw : {};

  return {
    instruction: asString(firstValue(source, ['instruction', 'step', 'text', 'description'])),
    group: asString(source['group']),
  };
}

function firstValue(source: Record<string, unknown>, keys: string[]): unknown {
  const lookup = new Map(
    Object.keys(source).map((key) => [key.toLowerCase(), key] as const),
  );

  for (const key of keys) {
    const actual = lookup.get(key.toLowerCase());
    if (actual !== undefined) {
      return source[actual];
    }
  }

  return undefined;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function asArray(value: unknown): unknown[] {
  return Array.isArray(value) ? value : [];
}

function asString(value: unknown): string | undefined {
  if (typeof value === 'string') {
    return value;
  }

  if (typeof value === 'number' || typeof value === 'boolean') {
    return String(value);
  }

  return undefined;
}
