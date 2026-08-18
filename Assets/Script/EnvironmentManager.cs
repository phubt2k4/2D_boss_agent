using UnityEngine;

public class EnvironmentManager : MonoBehaviour
{
    public Transform botAgent;
    public Transform playerTarget;

    // Hàm dọn dẹp và reset vị trí khi Episode mới bắt đầu
    public void ResetEnvironment()
    {
        // 1. Tìm và xóa toàn bộ đạn cũ còn sót lại trên sân này
        Bullet[] oldBullets = GetComponentsInChildren<Bullet>();
        foreach (Bullet b in oldBullets)
        {
            Destroy(b.gameObject);
        }

        // 2. Đặt lại vị trí ngẫu nhiên cho Player ở nửa sân bên phải
        playerTarget.localPosition = new Vector3(
            Random.Range(5f, 12f), 
            Random.Range(-7f, 7f), 
            0f
        );

        // 3. Đặt lại vị trí ngẫu nhiên cho BotAgent ở nửa sân bên trái
        botAgent.localPosition = new Vector3(
            Random.Range(-12f, -5f), 
            Random.Range(-7f, 7f), 
            0f
        );
    }
}