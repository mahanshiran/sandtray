using UnityEngine;

namespace Sandplay.Core
{
    public partial class SceneBootstrapper
    {
        private void BuildAccountSettings(Transform parent)
        {
            _therapistProfileButton = SettingsAction(parent, "Therapist profile", "TherapistProfileButton", "Edit profile",
                OpenTherapistProfile, grouped: true);
            RefreshAccountSettings();
        }

        private void RefreshAccountSettings()
        {
            if (_therapistProfileButton != null)
                _therapistProfileButton.transform.parent.gameObject.SetActive(CanUsePersonalClientDirectory);
            if (_organizationWorkspaceButton != null)
                _organizationWorkspaceButton.transform.parent.gameObject.SetActive(false);
            RefreshClientNavigationVisibility();
            RefreshSettingsValues();
        }
    }
}
