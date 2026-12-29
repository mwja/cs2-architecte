// C# <-> TS binding names. C# side: src/Architecte.Mod/Systems/UI/ArchitecteUISystem.cs (group = mod id).
import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";
import { DesignSummaryDto, DraftDto, PreviewDto, ServiceTypeDto, StatusDto, StyleDto } from "domain";

const G = mod.id;

/** False until the integration layer has registered IDesignLibrary + IDesignPreviewer. */
export const ready$ = bindValue<boolean>(G, "Ready", false);
/** Bound by C# (ArchitecteUISystem) once the mod has loaded; the default false hides the button if it never did. */
export const active$ = bindValue<boolean>(G, "Active", false);
export const panelOpen$ = bindValue<boolean>(G, "PanelOpen", false);
export const draft$ = bindValue<DraftDto | null>(G, "Draft", null);
export const preview$ = bindValue<PreviewDto | null>(G, "Preview", null);
export const designs$ = bindValue<DesignSummaryDto[]>(G, "Designs", []);
export const styles$ = bindValue<StyleDto[]>(G, "Styles", []);
export const shareCode$ = bindValue<string>(G, "ShareCode", "");
export const status$ = bindValue<StatusDto | null>(G, "Status", null);
/** Bumped by C# (OpenDesignEditor) to show Library → Edit on the current draft. */
export const editRequest$ = bindValue<number>(G, "EditRequest", 0);
/** Bumped when C# wants the panel on "New building" (toolbar shortcut tiles in the service menus). */
export const newRequest$ = bindValue<number>(G, "NewRequest", 0);
export const serviceTypes$ = bindValue<ServiceTypeDto[]>(G, "ServiceTypes", []);

export const setPanelOpen = (open: boolean) => trigger(G, "SetPanelOpen", open);
export const togglePanel = () => trigger(G, "TogglePanel");
/** Pushes the edited draft; C# stores it and recomputes the preview. Debounced by the caller. */
export const setDraft = (draft: DraftDto) => trigger(G, "SetDraft", draft);
export const newDesign = () => trigger(G, "NewDesign");
export const editDesign = (id: string) => trigger(G, "EditDesign", id);
export const duplicateDesign = (id: string) => trigger(G, "DuplicateDesign", id);
export const deleteDesign = (id: string) => trigger(G, "DeleteDesign", id);
/** Saves the current draft (asNew = save under a fresh id). */
export const saveDraft = (asNew: boolean) => trigger(G, "SaveDraft", asNew);
export const exportCode = (id: string) => trigger(G, "ExportCode", id);
export const importCode = (code: string) => trigger(G, "ImportCode", code);
/** Selected-info panel "Edit design": opens the panel on Library → Edit for that design. */
export const editDesignFromInfo = (id: string) => trigger(G, "EditDesignFromInfo", id);
