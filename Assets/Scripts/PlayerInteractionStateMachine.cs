using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    /// <summary>
    /// 3 etats strictement mutuellement exclusifs pour supprimer tout conflit de touches
    /// entre exploration FPS, vue zoomee Machine/Etabli et fenetres diegetiques (Quest Book / Vehicule / Menu).
    /// </summary>
    public enum PlayerInteractionState
    {
        FreeFPS = 0,         // Exploration & 1 objet/outil en main (PC: ZQSD, Fleches, E, A, R | Mobile: Joystick + HUD contextuel)
        WorkstationZoom = 1, // Vue zoomee Machine/Etabli facon Made by Hand (FPS & joystick masques, coupe guidee + QUITTER [A])
        DiegeticModal = 2    // Quest Book ouvert, Conduite Renault Trafic/Van, ou Menu Principal
    }

    /// <summary>
    /// Machine a etats stricte des commandes PC (E / A / R) & Tactile iPhone 16e :
    /// - Garantit qu'UN SEUL etat est actif a la fois.
    /// - Synchronise FPSInteractionController, WorkstationCameraFocus et MobileWoodworkingHUD.
    /// - Zero allocation par frame -> 60 FPS constants sur iPhone 16e Safari iOS WebGL.
    /// </summary>
    public class PlayerInteractionStateMachine : MonoBehaviour
    {
        public static PlayerInteractionStateMachine Instance { get; private set; }

        public FPSInteractionController fpsController;
        public DiegeticMainMenu mainMenu;

        public PlayerInteractionState CurrentState { get; private set; } = PlayerInteractionState.FreeFPS;
        public bool IsFreeFPS => CurrentState == PlayerInteractionState.FreeFPS;
        public bool IsWorkstationZoom => CurrentState == PlayerInteractionState.WorkstationZoom;
        public bool IsDiegeticModal => CurrentState == PlayerInteractionState.DiegeticModal;

        public event Action<PlayerInteractionState, PlayerInteractionState> OnStateChanged;
        private int _lastWorkRelayFrame = -1;

        private void Awake()
        {
            Instance = this;
            if (fpsController == null) fpsController = FindAnyObjectByType<FPSInteractionController>();
            if (mainMenu == null) mainMenu = FindAnyObjectByType<DiegeticMainMenu>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            SynchronizeState();

            // Relai direct garanti pour [F] (appui coup par coup & maintien) + bouton tactile TRAVAILLER
            // si un outil est en main en FreeFPS (evite tout blocage de raycast ou d'ordre d'execution!)
            if (CurrentState == PlayerInteractionState.FreeFPS
                && fpsController != null
                && fpsController.GameplayEnabled
                && fpsController.EquippedTool != null
                && _lastWorkRelayFrame != Time.frameCount)
            {
                Keyboard kb = Keyboard.current;
                bool fDown = kb != null && kb.fKey.wasPressedThisFrame;
                bool fHeld = kb != null && kb.fKey.isPressed;
                bool hudWork = MobileWoodworkingHUD.Instance != null && MobileWoodworkingHUD.Instance.IsWorkButtonHeld;
                if (fDown || fHeld || hudWork)
                {
                    TriggerWorkToolStep(fDown, Time.deltaTime);
                }
            }
        }

        /// <summary>
        /// Maintient strictement l'exclusivite mutuelle des 3 etats a chaque frame.
        /// </summary>
        public void SynchronizeState()
        {
            if (fpsController == null) fpsController = FindAnyObjectByType<FPSInteractionController>();

            PlayerInteractionState desired = ResolveAuthoritativeState();
            if (desired != CurrentState)
                TransitionTo(desired);
        }

        private PlayerInteractionState ResolveAuthoritativeState()
        {
            if (WorkstationCameraFocus.Instance != null && WorkstationCameraFocus.Instance.IsFocused)
                return PlayerInteractionState.WorkstationZoom;

            if (mainMenu != null && mainMenu.isActiveAndEnabled && mainMenu.IsMenuActive)
                return PlayerInteractionState.DiegeticModal;

            if (DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen)
                return PlayerInteractionState.DiegeticModal;

            TraficVehicleController trafic = TraficVehicleController.ActiveVehicle;
            if (trafic != null && trafic.IsPlayerSeated)
                return PlayerInteractionState.DiegeticModal;

            VanController van = VanController.ActiveDrivingVan;
            if (van != null && van.IsDriving)
                return PlayerInteractionState.DiegeticModal;

            return PlayerInteractionState.FreeFPS;
        }

        public void TransitionTo(PlayerInteractionState next)
        {
            if (next == CurrentState) return;
            PlayerInteractionState prev = CurrentState;
            CurrentState = next;

            if (next == PlayerInteractionState.WorkstationZoom)
            {
                if (fpsController != null && fpsController.GameplayEnabled)
                    fpsController.SetGameplayEnabled(false);
            }
            else if (next == PlayerInteractionState.FreeFPS && prev == PlayerInteractionState.WorkstationZoom)
            {
                if (fpsController != null && !fpsController.GameplayEnabled)
                    fpsController.SetGameplayEnabled(true);
            }

            OnStateChanged?.Invoke(prev, next);
            MobileWoodworkingHUD.Instance?.RefreshContextualButtonsNow();
        }

        public bool RequestEnterWorkstationZoom(WoodCraftPiece wood, string stationTitle = "ETABLI — COUPE GUIDEE")
        {
            if (CurrentState != PlayerInteractionState.FreeFPS) return false;
            if (WorkstationCameraFocus.Instance == null) return false;

            bool ok = WorkstationCameraFocus.Instance.EnterFocus(wood, stationTitle);
            if (ok) TransitionTo(PlayerInteractionState.WorkstationZoom);
            return ok;
        }

        public void RequestExitWorkstationZoom(bool immediate = false)
        {
            if (WorkstationCameraFocus.Instance != null && (WorkstationCameraFocus.Instance.IsFocused || WorkstationCameraFocus.Instance.IsTransitioning))
            {
                WorkstationCameraFocus.Instance.ExitFocus(immediate);
            }
            TransitionTo(ResolveAuthoritativeState());
        }

        public void TriggerPrimaryAction()
        {
            SynchronizeState();
            if (CurrentState != PlayerInteractionState.FreeFPS || fpsController == null) return;
            fpsController.TriggerTouchPrimaryAction();
        }

        public void TriggerDropAction()
        {
            SynchronizeState();
            if (CurrentState != PlayerInteractionState.FreeFPS || fpsController == null) return;
            if (fpsController.PushedCart != null)
            {
                fpsController.PushedCart.SetPushed(fpsController, false);
                return;
            }
            fpsController.DropOrStowCurrentHandItem();
        }

        public void TriggerRotate90Action()
        {
            SynchronizeState();
            if (CurrentState != PlayerInteractionState.FreeFPS || fpsController == null) return;
            fpsController.TriggerRotateHeldPiece90();
        }

        /// <summary>
        /// Action de travail de l'outil tenu en main (touche F / Clic gauche sur PC, bouton TRAVAILLER sur iPhone 16e).
        /// </summary>
        public bool TriggerWorkToolStep(bool justPressed, float dt)
        {
            SynchronizeState();
            if (CurrentState != PlayerInteractionState.FreeFPS || fpsController == null) return false;
            _lastWorkRelayFrame = Time.frameCount;
            return fpsController.ProcessToolWorkAction(justPressed, dt);
        }

        public void MarkWorkActionHandledThisFrame()
        {
            _lastWorkRelayFrame = Time.frameCount;
        }

        public void TriggerExitZoomOrQuestBook()
        {
            SynchronizeState();
            if (WorkstationCameraFocus.Instance != null && WorkstationCameraFocus.Instance.IsFocused)
            {
                RequestExitWorkstationZoom(immediate: false);
                return;
            }
            if (DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen)
            {
                DiegeticQuestBook.Instance.CloseBook();
                SynchronizeState();
            }
        }
    }
}
