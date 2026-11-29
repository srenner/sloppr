import { PartialRecipeReader } from './partial-recipe-reader';

describe('PartialRecipeReader', () => {
  it('exposes the name and ingredients while the JSON is incomplete', () => {
    const reader = new PartialRecipeReader();

    let snapshot = reader.push('{"name":"Chicken');
    expect(snapshot.name).toBe('Chicken');
    expect(snapshot.ingredients).toEqual([]);

    snapshot = reader.push(' Rice Bowl","ingredients":[{"quantity":1,"unit":"cup","name":"ri');
    expect(snapshot.name).toBe('Chicken Rice Bowl');
    expect(snapshot.ingredients[0]?.label).toBe('1 cup ri');
  });

  it('decodes escapes split across chunks', () => {
    const reader = new PartialRecipeReader();

    expect(reader.push('{"name":"Chick\\u').name).toBe('Chick');
    expect(reader.push('00e9n"}').name).toBe('Chickén');
    expect(reader.push(',"description":"Line\\nTwo"}').description).toBe('Line\nTwo');
  });

  it('does not commit a number until a delimiter arrives', () => {
    const reader = new PartialRecipeReader();

    expect(reader.push('{"servingCount":1').servingCount).toBeUndefined();
    expect(reader.push('2}').servingCount).toBe('12');
  });

  it('collects steps in order', () => {
    const reader = new PartialRecipeReader();

    const snapshot = reader.push('{"steps":[{"instruction":"Chop"},{"instruction":"Cook"}]}');

    expect(snapshot.steps.map((step) => step.instruction)).toEqual(['Chop', 'Cook']);
  });

  it('reads steps from an alternate key', () => {
    const reader = new PartialRecipeReader();

    const snapshot = reader.push('{"instructions":["Chop","Cook"]}');

    expect(snapshot.steps.map((step) => step.instruction)).toEqual(['Chop', 'Cook']);
  });

  it('drops steps that have no instruction text yet', () => {
    const reader = new PartialRecipeReader();

    const snapshot = reader.push(
      '{"steps":[{"group":"Sauce"},{"instruction":"Simmer"},{"instruction":""},{"instruction":"  "}]}',
    );

    expect(snapshot.steps).toEqual([{ instruction: 'Simmer', group: undefined }]);
  });

  it('drops ingredients that have no name yet', () => {
    const reader = new PartialRecipeReader();

    const snapshot = reader.push(
      '{"ingredients":[{},{"note":"finely chopped"},{"quantity":1,"unit":"cup"},{"name":"rice"},{"name":"  "}]}',
    );

    expect(snapshot.ingredients.map((ingredient) => ingredient.label)).toEqual(['rice']);
  });

  it('ignores malformed input', () => {
    const reader = new PartialRecipeReader();

    expect(() => reader.push('not json')).not.toThrow();
    expect(reader.push('{"name":"Rice"}').name).toBe('Rice');
  });
});
