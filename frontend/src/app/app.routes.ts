import { inject } from '@angular/core';
import { CanActivateFn, Router, Routes } from '@angular/router';
import { Auth } from './core/api';
const authenticated: CanActivateFn = () =>
  inject(Auth).user() ? true : inject(Router).createUrlTree(['/entrar']);
export const routes: Routes = [
  { path: 'agenda', canActivate: [authenticated], loadComponent: () => import('./features/calendar').then(m => m.CalendarPage) },
  { path: 'biblioteca', canActivate: [authenticated], loadComponent: () => import('./features/guides').then(m => m.GuidesPage) },
  { path: 'simulados', canActivate: [authenticated], loadComponent: () => import('./features/simulations').then(m => m.SimulationsPage) },
  { path: 'simulados/:id', canActivate: [authenticated], loadComponent: () => import('./features/simulations').then(m => m.SimulationsPage) },
  { path: 'ia', canActivate: [authenticated], loadComponent: () => import('./features/ai').then((m) => m.AiPage) },
  { path: 'entrar', loadComponent: () => import('./features/auth').then((m) => m.AuthPage) },
  {
    path: '',
    canActivate: [authenticated],
    pathMatch: 'full',
    loadComponent: () => import('./features/dashboard').then((m) => m.DashboardPage),
  },
  {
    path: 'temas',
    canActivate: [authenticated],
    loadComponent: () => import('./features/topics').then((m) => m.TopicsPage),
  },
  {
    path: 'questoes',
    canActivate: [authenticated],
    loadComponent: () => import('./features/questions').then((m) => m.QuestionsPage),
  },
  {
    path: 'editais',
    canActivate: [authenticated],
    loadComponent: () => import('./features/notices').then((m) => m.NoticesPage),
  },
  {
    path: 'estudar',
    canActivate: [authenticated],
    loadComponent: () => import('./features/study').then((m) => m.StudyPage),
  },
  {
    path: 'estudar/:id',
    canActivate: [authenticated],
    loadComponent: () => import('./features/study').then((m) => m.StudyPage),
  },
  {
    path: 'historico',
    canActivate: [authenticated],
    loadComponent: () => import('./features/history').then((m) => m.HistoryPage),
  },
  { path: '**', redirectTo: '' },
];
