using UnityEngine;
using UnityEngine.SceneManagement;

public class CreditsScroll : MonoBehaviour
{
    public float scrollSpeed = 80f;
    public float endPosition = 1600f;

    private RectTransform credits;

    void Start()
    {
        credits = GetComponent<RectTransform>();
    }

    void Update()
    {
        credits.anchoredPosition +=
            Vector2.up * scrollSpeed * Time.unscaledDeltaTime;

        if (credits.anchoredPosition.y >= endPosition)
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            SceneManager.LoadScene("MainMenu");
        }
    }
}
