// Browser mock of cs2/api for the dev harness. Values live in memory; triggers go to mockBackend.
import type * as Api from "cs2/api";
import { useEffect, useState } from "react";

type Listener = (v: any) => void;
const values = new Map<string, any>();
const listeners = new Map<string, Set<Listener>>();
const handlers = new Map<string, (...args: any[]) => void>();
const k = (g: string, n: string) => `${g}.${n}`;

export function mockSet(group: string, name: string, value: any) {
  values.set(k(group, name), value);
  listeners.get(k(group, name))?.forEach((l) => l(value));
}
export function mockOnTrigger(group: string, name: string, fn: (...args: any[]) => void) {
  handlers.set(k(group, name), fn);
}

export const bindValue: typeof Api.bindValue = <T>(group: string, name: string, fallback?: T) => {
  const key = k(group, name);
  if (!values.has(key)) values.set(key, fallback);
  const binding: Api.ValueBinding<T> = {
    get value() {
      return values.get(key);
    },
    subscribe(listener?: Api.BindingListener<T>) {
      let current: Api.BindingListener<T> | undefined = listener;
      const l: Listener = (v) => current?.(v);
      if (!listeners.has(key)) listeners.set(key, new Set());
      listeners.get(key)!.add(l);
      return {
        get value() {
          return values.get(key);
        },
        setChangeListener(n: Api.BindingListener<T>) {
          current = n;
        },
        dispose() {
          listeners.get(key)!.delete(l);
        },
      };
    },
    dispose() {},
  };
  return binding;
};

export const trigger: typeof Api.trigger = (group, name, ...args) => {
  console.log("trigger", name, ...args);
  const h = handlers.get(k(group, name));
  // Async like the real bridge.
  setTimeout(() => h?.(...args), 0);
};

export const call: typeof Api.call = () => Promise.reject(new Error("not mocked"));

export const useValue: typeof Api.useValue = <V>(binding: Api.ValueBinding<V>) => {
  const [v, setV] = useState(binding.value);
  useEffect(() => {
    const sub = binding.subscribe(setV);
    setV(sub.value);
    return () => sub.dispose();
  }, [binding]);
  return v;
};
