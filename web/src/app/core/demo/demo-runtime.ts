import { HttpInterceptorFn } from '@angular/common/http';
import { EnvironmentProviders, Provider } from '@angular/core';

export function getDemoInterceptors(): HttpInterceptorFn[] {
  return [];
}

export function getDemoProviders(): (Provider | EnvironmentProviders)[] {
  return [];
}
