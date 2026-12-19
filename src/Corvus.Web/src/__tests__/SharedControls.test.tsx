import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { Button } from '../components/ui/Button';
import { Segment } from '../components/ui/Segment';
import { SegmentedTabs } from '../components/ui/SegmentedTabs';
import { FilterChip } from '../components/ui/FilterChip';

afterEach(cleanup);

it('keeps the accessible label while blocking duplicate actions', () => {
  const click = vi.fn();
  render(<Button isLoading onClick={click}>Save</Button>);
  const button = screen.getByRole('button', { name: 'Save' });
  expect(button).toBeDisabled();
  expect(button).toHaveAttribute('aria-busy', 'true');
  fireEvent.click(button);
  expect(click).not.toHaveBeenCalled();
});

it('reports filter state to assistive technology', () => {
  render(<FilterChip selected label="Running" onClick={vi.fn()} />);
  expect(screen.getByRole('button', { pressed: true })).toHaveTextContent('Running');
});

it.each(['segment', 'tabs'])('moves between %s options with arrows, Home and End', kind => {
  const change = vi.fn();
  const tabs = ['one', 'two', 'three'].map(id => ({ id, label: id, value: id }));
  render(kind === 'segment' ? <Segment options={tabs} value="one" onChange={change} />
    : <SegmentedTabs tabs={tabs} activeTab="one" onChange={change} />);
  const controls = screen.getAllByRole('tab');
  expect(controls.map(control => control.tabIndex)).toEqual([0, -1, -1]);
  controls[0].focus();
  for (const [key, index] of [['ArrowLeft', 2], ['ArrowRight', 0], ['End', 2], ['Home', 0]] as const) {
    fireEvent.keyDown(document.activeElement!, { key });
    expect(controls[index]).toHaveFocus();
    expect(change).toHaveBeenLastCalledWith(tabs[index].id);
  }
});
