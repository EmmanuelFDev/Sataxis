import type { ReactElement } from 'react';
import { cn } from '@/lib/utils';
import { Tabs, type TabsProps } from './Tabs';

export type DrawerTabsProps<Value extends string = string> = Omit<TabsProps<Value>, 'variant'>;

/**
 * Tabs for read-only and operational drawer details.
 *
 * Base Tabs intentionally remain transparent so forms and page-level tabs do
 * not inherit a drawer surface merely because they render inside SplitLayout.
 */
export function DrawerTabs<Value extends string = string>(
  props: DrawerTabsProps<Value>,
): ReactElement {
  return (
    <Tabs<Value>
      {...props}
      className={cn('drawerTabs', props.className)}
      variant="detail"
    />
  );
}

export default DrawerTabs;
